using System.Collections.Concurrent;
using System.Text.Json.Serialization;
using VnEinvoice.Core.Models;

namespace VnEinvoice.Core.Networking;

public enum SessionState { Disconnected, Authenticating, Authenticated, Refreshing, HumanVerificationRequired, Expired, Failed }
public readonly record struct SessionKey(Guid AccountId, TaxPortalKind PortalId);
public sealed class SessionSnapshot(string? token, long version, DateTimeOffset? expiresAt)
{
    [JsonIgnore] public string? Token { get; } = token;
    public long Version { get; } = version;
    public DateTimeOffset? ExpiresAt { get; } = expiresAt;
    public bool Usable => !string.IsNullOrEmpty(Token) && (ExpiresAt == null || ExpiresAt > DateTimeOffset.UtcNow);
    public override string ToString() => $"Session version {Version}";
}
public sealed class PortalSession
{
    private readonly object sync = new();
    private string? token;
    private long version;
    private DateTimeOffset? expiresAt;
    private SessionState state;
    public SemaphoreSlim AuthenticationLock { get; } = new(1, 1);
    public SessionState State { get { lock (sync) return state; } }
    public SessionSnapshot Snapshot() { lock (sync) return new(token, version, expiresAt); }
    internal void SetState(SessionState value) { lock (sync) state = value; }
    internal void Establish(string value, DateTimeOffset? expiry) { lock (sync) { token = value; expiresAt = expiry; version++; state = SessionState.Authenticated; } }
    internal void Clear() { lock (sync) { token = null; expiresAt = null; version++; state = SessionState.Disconnected; } }
}
public interface ISessionManager
{
    PortalSession Get(SessionKey key);
    void Establish(SessionKey key, string token, DateTimeOffset? reliableExpiry = null);
    void SetState(SessionKey key, SessionState state);
    void Logout(SessionKey key);
    event Action<SessionKey, SessionState>? StateChanged;
    event Action<SessionKey>? LoggedOut;
}
public sealed class SessionManager : ISessionManager, IDisposable
{
    private readonly ConcurrentDictionary<SessionKey, PortalSession> sessions = new();
    public event Action<SessionKey, SessionState>? StateChanged;
    public event Action<SessionKey>? LoggedOut;
    public PortalSession Get(SessionKey key)
    {
        if (key.AccountId == Guid.Empty || !Enum.IsDefined(key.PortalId)) throw new ArgumentException("Phiên doanh nghiệp không hợp lệ.");
        return sessions.GetOrAdd(key, _ => new());
    }
    public void Establish(SessionKey key, string token, DateTimeOffset? reliableExpiry = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(token); Get(key).Establish(token, reliableExpiry); StateChanged?.Invoke(key, SessionState.Authenticated);
    }
    public void SetState(SessionKey key, SessionState state) { Get(key).SetState(state); StateChanged?.Invoke(key, state); }
    public void Logout(SessionKey key) { Get(key).Clear(); LoggedOut?.Invoke(key); StateChanged?.Invoke(key, SessionState.Disconnected); }
    public void Dispose() { foreach (var key in sessions.Keys) Logout(key); sessions.Clear(); }
}
public sealed class AuthenticationResult(string token, DateTimeOffset? reliableExpiry = null)
{
    [JsonIgnore] public string Token { get; } = token;
    public DateTimeOffset? ReliableExpiry { get; } = reliableExpiry;
}
public interface IAuthenticationService
{
    bool SupportsRefresh { get; }
    Task<AuthenticationResult?> RefreshAsync(SessionKey key, SessionSnapshot previous, CancellationToken ct);
    Task<AuthenticationResult?> ReauthenticateAsync(SessionKey key, CancellationToken ct);
}
public sealed class AuthenticationRequiredException : Exception
{
    public AuthenticationRequiredException(string message = "Cần đăng nhập và nhập CAPTCHA để tiếp tục.") : base(message) { }
}
public sealed class AuthenticationCoordinator(ISessionManager sessions, IAuthenticationService authentication)
{
    public Task<SessionSnapshot> EnsureAsync(SessionKey key, CancellationToken ct) => AcquireAsync(key, null, ct);
    public Task<SessionSnapshot> RecoverUnauthorizedAsync(SessionKey key, long failedVersion, CancellationToken ct) => AcquireAsync(key, failedVersion, ct);
    private async Task<SessionSnapshot> AcquireAsync(SessionKey key, long? failedVersion, CancellationToken ct)
    {
        var session = sessions.Get(key);
        bool Usable(SessionSnapshot snapshot) => session.State == SessionState.Authenticated && snapshot.Usable && (failedVersion == null
            ? !(authentication.SupportsRefresh && snapshot.ExpiresAt < DateTimeOffset.UtcNow.AddSeconds(30))
            : snapshot.Version != failedVersion);
        var current = session.Snapshot(); if (Usable(current)) return current;
        await session.AuthenticationLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            current = session.Snapshot(); if (Usable(current)) return current;
            if (session.State == SessionState.HumanVerificationRequired) throw new AuthenticationRequiredException();
            sessions.SetState(key, current.Token != null ? SessionState.Refreshing : SessionState.Authenticating);
            var refreshed = current.Token != null && authentication.SupportsRefresh
                ? await authentication.RefreshAsync(key, current, ct).ConfigureAwait(false) : null;
            refreshed ??= await authentication.ReauthenticateAsync(key, ct).ConfigureAwait(false);
            if (refreshed == null)
            {
                sessions.SetState(key, SessionState.HumanVerificationRequired); throw new AuthenticationRequiredException();
            }
            // Logout while authentication was in flight must not revive the session.
            if (session.Snapshot().Version != current.Version) return Usable(session.Snapshot()) ? session.Snapshot() : throw new AuthenticationRequiredException();
            sessions.Establish(key, refreshed.Token, refreshed.ReliableExpiry);
            return session.Snapshot();
        }
        catch (AuthenticationRequiredException) { throw; }
        catch (OperationCanceledException) { sessions.SetState(key, current.Usable ? SessionState.Authenticated : SessionState.Expired); throw; }
        catch { sessions.SetState(key, SessionState.Failed); throw; }
        finally { session.AuthenticationLock.Release(); }
    }
}
