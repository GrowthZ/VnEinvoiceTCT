using System.Net;
using VnEinvoice.Core.Models;
using VnEinvoice.Core.Networking;

namespace VnEinvoice.Infrastructure;

public sealed class GdtAuthenticationService : IAuthenticationService
{
    public bool SupportsRefresh => false; // No refresh contract has been verified on this portal.
    public Task<AuthenticationResult?> RefreshAsync(SessionKey key, SessionSnapshot previous, CancellationToken ct) => Task.FromResult<AuthenticationResult?>(null);
    public Task<AuthenticationResult?> ReauthenticateAsync(SessionKey key, CancellationToken ct) => Task.FromResult<AuthenticationResult?>(null);
}
public sealed class GdtPortalRuntime : IDisposable
{
    public SessionManager Sessions { get; } = new();
    public AdaptiveRequestRateLimiter Limiter { get; }
    public PortalCircuitBreaker Circuit { get; } = new();
    public HttpService Http { get; }
    /// <summary>
    /// Đo 13/10/2026: giờ cao điểm /api/query mất 12–25 giây mới trả, gateway của cổng tự trả 504 sau 60 giây.
    /// Trình duyệt chờ tới giới hạn đó nên mỗi lần thử cũng chờ 65 giây; cắt ở 30 giây làm hỏng các request chậm nhưng vẫn thành công.
    /// </summary>
    public AuthenticatedHttpClient Client { get; }
    /// <summary>
    /// Riêng cho /api/sco-query (HĐ máy tính tiền): hay treo tới 504 ngay cả khi /api/query bình thường, gọi lại thường có kết quả ngay.
    /// Timeout ngắn, retry nhanh và circuit riêng để lỗi máy tính tiền không chặn tra cứu HĐ điện tử.
    /// </summary>
    public AuthenticatedHttpClient CashRegisterClient { get; }
    /// <summary>Số request song song tối đa mỗi MST (settings.json: PortalConcurrency).</summary>
    public int Concurrency { get; }
    private readonly PortalSessionStore? sessionStore;
    /// <param name="sessionStore">Giữ phiên HĐĐT qua các lần mở phần mềm; null (test) thì phiên chỉ sống trong RAM.</param>
    public GdtPortalRuntime(AppSettings settings, Func<CookieContainer, HttpMessageHandler>? handlerFactory = null, PortalSessionStore? sessionStore = null)
    {
        // Song song trong cùng MST: đo 13/10/2026 gửi 4 request cùng lúc thì cổng trả 429, nên mặc định 2 (settings.json: PortalConcurrency).
        // Gặp 429/503 thì Limiter tự giãn khoảng cách giữa các request, thành công thì thu hẹp dần.
        Concurrency = settings.PortalConcurrency;
        Limiter = new(TimeSpan.FromMilliseconds(settings.PortalMinimumIntervalMs), settings.PortalConcurrency, settings.PortalConcurrency);
        Http = new(new PortalHttpOptions { BaseUri = new("https://hoadondientu.gdt.gov.vn/"), MaxRetries = 0, MinimumRequestInterval = TimeSpan.Zero, Timeout = TimeSpan.FromSeconds(70), MaxConcurrentRequestsPerAccount = settings.PortalConcurrency }, handlerFactory);
        Client = new(Http, Sessions, new(Sessions, new GdtAuthenticationService()), Limiter, new(), Circuit, TimeSpan.FromSeconds(65));
        CashRegisterClient = new(Http, Sessions, new(Sessions, new GdtAuthenticationService()), Limiter, new(maxRetries: 2, baseDelay: TimeSpan.FromMilliseconds(500)), new(), TimeSpan.FromSeconds(20));
        Sessions.LoggedOut += key => { if (key.PortalId == TaxPortalKind.EInvoice) Http.ClearSession(key.AccountId); };
        this.sessionStore = sessionStore; sessionStore?.Attach(Sessions);
    }
    public void Dispose() { sessionStore?.Detach(); Sessions.Dispose(); Http.Dispose(); }
}
