using System.IO;
using System.Text;
using VnEinvoice.Core.Models;
using VnEinvoice.Core.Networking;
using VnEinvoice.Infrastructure;
using Xunit;

namespace VnEinvoice.Integration.Tests;

[Trait("Category", "Integration")]
public sealed class PortalSessionStoreTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "VnEinvoiceTests", Guid.NewGuid().ToString("N"));
    private string FilePath => Path.Combine(root, "sessions.dat");
    private DateTimeOffset now = new(2026, 12, 3, 6, 0, 0, TimeSpan.Zero);
    private static readonly Guid Account = Guid.NewGuid();
    private static SessionKey Key => new(Account, TaxPortalKind.EInvoice);

    // Mã hóa thật (DPAPI) do Desktop truyền vào; test chỉ cần một phép đảo ngược được và khác bản rõ.
    private PortalSessionStore NewStore() => new(FilePath, s => "P:" + Convert.ToBase64String(Encoding.UTF8.GetBytes(s)),
        s => s.StartsWith("P:", StringComparison.Ordinal) ? Encoding.UTF8.GetString(Convert.FromBase64String(s[2..])) : throw new FormatException(), () => now);
    private static string Jwt(DateTimeOffset exp) => "eyJhbGciOiJIUzI1NiJ9." + Convert.ToBase64String(Encoding.UTF8.GetBytes($"{{\"sub\":\"0100000001\",\"exp\":{exp.ToUnixTimeSeconds()}}}"))
        .TrimEnd('=').Replace('+', '-').Replace('/', '_') + ".signature";

    [Fact]
    public void Login_IsRestoredAfterRestart_AndClosingDoesNotForgetIt()
    {
        var token = Jwt(now.AddHours(8));
        using (var runtime = new GdtPortalRuntime(new(), sessionStore: NewStore())) runtime.Sessions.Establish(Key, token);
        Assert.DoesNotContain(token, File.ReadAllText(FilePath)); // tệp không chứa token dạng rõ

        using var restarted = new GdtPortalRuntime(new(), sessionStore: NewStore());
        var session = restarted.Sessions.Get(Key);
        Assert.Equal(SessionState.Authenticated, session.State);
        Assert.Equal(token, session.Snapshot().Token);
        Assert.Equal(now.AddHours(8), session.Snapshot().ExpiresAt);
    }

    [Fact]
    public void Logout_AndPortalRejection_ForgetTheSession()
    {
        var store = NewStore(); var sessions = new SessionManager(); store.Attach(sessions);
        sessions.Establish(Key, Jwt(now.AddHours(8)));
        sessions.Logout(Key);
        Assert.False(File.Exists(FilePath));

        sessions.Establish(Key, Jwt(now.AddHours(8)));
        Assert.True(File.Exists(FilePath));
        sessions.SetState(Key, SessionState.HumanVerificationRequired); // cổng trả 401 với token đã giữ
        Assert.False(File.Exists(FilePath));
    }

    [Fact]
    public void ExpiredOrNearlyExpiredSessions_AreNotRestored_AndArePruned()
    {
        var other = Guid.NewGuid();
        var store = NewStore(); var sessions = new SessionManager(); store.Attach(sessions);
        sessions.Establish(Key, Jwt(now.AddMinutes(2)));
        sessions.Establish(new(other, TaxPortalKind.EInvoice), Jwt(now.AddHours(3)));
        store.Detach();

        var restored = new SessionManager(); NewStore().Attach(restored);
        Assert.NotEqual(SessionState.Authenticated, restored.Get(Key).State);
        Assert.Equal(SessionState.Authenticated, restored.Get(new(other, TaxPortalKind.EInvoice)).State);

        now = now.AddHours(4);
        var later = new SessionManager(); NewStore().Attach(later);
        Assert.NotEqual(SessionState.Authenticated, later.Get(new(other, TaxPortalKind.EInvoice)).State);
        Assert.False(File.Exists(FilePath));
    }

    [Fact]
    public void TokenWithoutReadableExpiry_UsesFallbackLifetime()
    {
        Assert.Null(PortalSessionStore.ReadExpiry("opaque-token"));
        Assert.Equal(now.AddHours(1), PortalSessionStore.ReadExpiry(Jwt(now.AddHours(1))));

        var store = NewStore(); var sessions = new SessionManager(); store.Attach(sessions);
        sessions.Establish(Key, "opaque-token");
        store.Detach();
        var restored = new SessionManager(); NewStore().Attach(restored);
        Assert.Equal(now + PortalSessionStore.FallbackLifetime, restored.Get(Key).Snapshot().ExpiresAt);
    }

    [Fact]
    public void UnreadableFile_StartsWithoutSessions()
    {
        Directory.CreateDirectory(root); File.WriteAllText(FilePath, "not-protected"); // vd đổi tài khoản Windows: DPAPI không giải mã được
        using var runtime = new GdtPortalRuntime(new(), sessionStore: NewStore());
        Assert.NotEqual(SessionState.Authenticated, runtime.Sessions.Get(Key).State);
        runtime.Sessions.Establish(Key, Jwt(now.AddHours(8)));
        using var restarted = new GdtPortalRuntime(new(), sessionStore: NewStore());
        Assert.Equal(SessionState.Authenticated, restarted.Sessions.Get(Key).State);
    }

    [Fact]
    public void OtherPortals_AreNotPersisted()
    {
        var store = NewStore(); var sessions = new SessionManager(); store.Attach(sessions);
        sessions.Establish(new(Account, TaxPortalKind.ETax), Jwt(now.AddHours(8)));
        Assert.False(File.Exists(FilePath));
    }

    public void Dispose() { if (Directory.Exists(root)) Directory.Delete(root, true); }
}
