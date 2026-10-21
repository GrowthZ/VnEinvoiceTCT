using VnEinvoice.Core.Networking;

namespace VnEinvoice.Core.Tests.Fakes;

internal sealed class FakeAuthenticationService : IAuthenticationService
{
    public bool SupportsRefresh { get; init; } = true;
    public int RefreshCalls { get; private set; }
    public int ReauthenticateCalls { get; private set; }
    public Func<SessionKey, SessionSnapshot, CancellationToken, Task<AuthenticationResult?>> Refresh { get; init; }
        = (_, _, _) => Task.FromResult<AuthenticationResult?>(null);
    public Func<SessionKey, CancellationToken, Task<AuthenticationResult?>> Reauthenticate { get; init; }
        = (_, _) => Task.FromResult<AuthenticationResult?>(null);

    public Task<AuthenticationResult?> RefreshAsync(SessionKey key, SessionSnapshot previous, CancellationToken ct)
    {
        RefreshCalls++;
        return Refresh(key, previous, ct);
    }

    public Task<AuthenticationResult?> ReauthenticateAsync(SessionKey key, CancellationToken ct)
    {
        ReauthenticateCalls++;
        return Reauthenticate(key, ct);
    }
}
