using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;

namespace VnEinvoice.Core.Networking;

/// <summary>
/// Một service dùng chung toàn ứng dụng, nhưng MỖI AccountId có HttpClient/CookieContainer/token
/// riêng. Request factory bắt buộc tạo request MỚI để retry không gửi lại đối tượng đã sử dụng.
/// Chỉ auto-retry GET/HEAD/OPTIONS (không retry POST thay mặt người dùng).
/// </summary>
public sealed class HttpService : IDisposable
{
    private readonly PortalHttpOptions _options;
    private readonly Func<CookieContainer, HttpMessageHandler> _handlerFactory;
    private readonly ConcurrentDictionary<Guid, ScopedPortalSession> _sessions = new();
    private bool _disposed;

    public HttpService(PortalHttpOptions options,
        Func<CookieContainer, HttpMessageHandler>? handlerFactory = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.Validate();
        _options = options;
        _handlerFactory = handlerFactory ?? CreateDefaultHandler;
    }

    public void SetBearerToken(Guid accountId, string token)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(token);
        GetSession(accountId).BearerToken = token;
    }

    public string? GetJSessionId(Guid accountId)
    {
        var cookies = GetSession(accountId).Cookies.GetCookies(_options.BaseUri);
        return cookies["JSESSIONID"]?.Value;
    }

    public async Task<HttpResponseMessage> SendAsync(
        Guid accountId,
        Func<HttpRequestMessage> requestFactory,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(requestFactory);
        var session = GetSession(accountId);
        await session.Gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (session.Invalidated) throw new OperationCanceledException("Phiên đã đăng xuất.");
            // Giới hạn request đồng thời cùng MST (MaxConcurrentRequestsPerAccount). Các MST khác vẫn độc lập.
            for (var attempt = 0; attempt <= _options.MaxRetries; attempt++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                using var request = requestFactory()
                    ?? throw new InvalidOperationException("Request factory đã trả về null.");
                ValidateAndNormalizeUri(request);

                var retryableMethod = request.Method == HttpMethod.Get
                    || request.Method == HttpMethod.Head || request.Method == HttpMethod.Options;

                // Không chia sẻ Authorization header trên HttpClient toàn cục.
                var token = session.BearerToken;
                if (!string.IsNullOrWhiteSpace(token))
                    request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                // Frontend HĐĐT gắn UUID mới cho mọi request; thiếu header này cổng trả 403
                // "Hệ thống phát hiện hành vi không hợp lệ" trước cả bước kiểm tra CAPTCHA.
                request.Headers.TryAddWithoutValidation("request-id", Guid.NewGuid().ToString());

                await ThrottleAsync(session, cancellationToken).ConfigureAwait(false);
                try
                {
                    var response = await session.Client.SendAsync(request,
                        HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                        .ConfigureAwait(false);

                    if (response.StatusCode == HttpStatusCode.BadGateway
                        && retryableMethod && attempt < _options.MaxRetries)
                    {
                        response.Dispose();
                        Debug.WriteLine($"[HTTP] Retry after 502; attempt={attempt + 1}");
                        await Task.Delay(_options.RetryDelay, cancellationToken).ConfigureAwait(false);
                        continue;
                    }

                    // Caller PHẢI Dispose() response (bao gồm khi HTTP 4xx/5xx).
                    return response;
                }
                catch (OperationCanceledException) when (
                    !cancellationToken.IsCancellationRequested
                    && retryableMethod && attempt < _options.MaxRetries)
                {
                    Debug.WriteLine($"[HTTP] Retry after timeout; attempt={attempt + 1}");
                    await Task.Delay(_options.RetryDelay, cancellationToken).ConfigureAwait(false);
                }
            }
            throw new InvalidOperationException("Retry loop kết thúc ngoài dự kiến.");
        }
        finally
        {
            session.Gate.Release();
        }
    }

    /// <summary>Đăng xuất: xóa cookie/token trong RAM. Tránh gọi khi đang có download dở.</summary>
    public void ClearSession(Guid accountId)
    {
        if (_sessions.TryRemove(accountId, out var session)) session.Dispose();
    }

    private ScopedPortalSession GetSession(Guid accountId)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (accountId == Guid.Empty) throw new ArgumentException("AccountId không hợp lệ.", nameof(accountId));
        return _sessions.GetOrAdd(accountId, _ =>
        {
            var cookies = new CookieContainer();
            var client = new HttpClient(_handlerFactory(cookies), disposeHandler: true)
            {
                BaseAddress = _options.BaseUri,
                Timeout = _options.Timeout
            };
            client.DefaultRequestHeaders.Accept.ParseAdd("application/json, text/plain, */*");
            client.DefaultRequestHeaders.AcceptLanguage.ParseAdd("vi-VN, vi;q=0.9, en-US;q=0.8");
            client.DefaultRequestHeaders.UserAgent.ParseAdd(
                "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/141.0.0.0 Safari/537.36");
            return new ScopedPortalSession(client, cookies, _options.MaxConcurrentRequestsPerAccount);
        });
    }

    private void ValidateAndNormalizeUri(HttpRequestMessage request)
    {
        var requestUri = request.RequestUri
            ?? throw new InvalidOperationException("RequestUri không được null.");
        var absolute = requestUri.IsAbsoluteUri ? requestUri : new Uri(_options.BaseUri, requestUri);
        if (absolute.Scheme != Uri.UriSchemeHttps
            || !string.Equals(absolute.Authority, _options.BaseUri.Authority, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Chặn gửi cookie/token sang domain không được phép.");
        request.RequestUri = absolute;
    }

    private async Task ThrottleAsync(ScopedPortalSession session, CancellationToken cancellationToken)
    {
        var delay = _options.MinimumRequestInterval - (DateTimeOffset.UtcNow - session.LastSentUtc);
        if (delay > TimeSpan.Zero) await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
        session.LastSentUtc = DateTimeOffset.UtcNow;
    }

    private static HttpMessageHandler CreateDefaultHandler(CookieContainer cookies) =>
        new HttpClientHandler
        {
            CookieContainer = cookies,
            UseCookies = true,
            AllowAutoRedirect = false, // không tự động forward Authorization sang host khác
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
        };

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        foreach (var pair in _sessions) pair.Value.Dispose();
        _sessions.Clear();
    }

    private sealed class ScopedPortalSession : IDisposable
    {
        public ScopedPortalSession(HttpClient client, CookieContainer cookies, int concurrency)
        {
            Client = client;
            Cookies = cookies;
            Gate = new(concurrency, concurrency);
        }

        public HttpClient Client { get; }
        public CookieContainer Cookies { get; }
        public SemaphoreSlim Gate { get; }
        public string? BearerToken { get; set; }
        public volatile bool Invalidated;
        public DateTimeOffset LastSentUtc { get; set; } = DateTimeOffset.MinValue;

        public void Dispose()
        {
            Invalidated = true;
            BearerToken = null;
            Client.Dispose();
            // Waiters may still release this gate after logout; let GC reclaim it after they finish.
        }
    }
}
