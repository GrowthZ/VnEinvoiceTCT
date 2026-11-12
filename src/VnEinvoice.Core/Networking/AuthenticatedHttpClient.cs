using System.Net;
using System.Net.Http.Headers;

namespace VnEinvoice.Core.Networking;

public sealed class AuthenticatedHttpClient(HttpService http, ISessionManager sessions, AuthenticationCoordinator authentication,
    IRequestRateLimiter limiter, HttpRetryPolicy retries, PortalCircuitBreaker circuit, TimeSpan? attemptTimeout = null)
{
    /// <param name="notAuthFailure">401 mà hàm này trả true (vd cổng báo sai CAPTCHA tra cứu) được trả về cho bên gọi, không coi là phiên hết hạn.</param>
    public async Task<HttpResponseMessage> SendAsync(SessionKey key, Func<HttpRequestMessage> factory, CancellationToken ct, bool authenticated = true,
        Func<HttpResponseMessage, CancellationToken, Task<bool>>? notAuthFailure = null)
    {
        using var preview = factory(); var safe = preview.Method == HttpMethod.Get || preview.Method == HttpMethod.Head || preview.Method == HttpMethod.Options;
        var snapshot = authenticated ? await authentication.EnsureAsync(key, ct).ConfigureAwait(false) : null;
        for (var authAttempt = 0; ; authAttempt++)
        {
            var response = await retries.ExecuteAsync(async cancellation =>
            {
                using var lease = await limiter.AcquireAsync(key, cancellation).ConfigureAwait(false);
                circuit.BeforeRequest();
                try
                {
                    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation); timeout.CancelAfter(attemptTimeout ?? TimeSpan.FromSeconds(45));
                    var result = await http.SendAsync(key.AccountId, () =>
                    {
                        var request = factory();
                        if (snapshot?.Token is { } token) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                        return request;
                    }, timeout.Token).ConfigureAwait(false);
                    try { await result.Content.LoadIntoBufferAsync(32 * 1024 * 1024, timeout.Token).ConfigureAwait(false); }
                    catch { result.Dispose(); throw; }
                    limiter.Observe(result);
                    if (HttpRetryPolicy.IsTransient(result.StatusCode)) circuit.Failure();
                    else if (result.IsSuccessStatusCode) circuit.Success(); else circuit.ReleaseProbe();
                    return result;
                }
                catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { circuit.ReleaseProbe(); throw; }
                catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException) { circuit.Failure(); throw; }
            }, safe, ct).ConfigureAwait(false);
            if (!authenticated || response.StatusCode != HttpStatusCode.Unauthorized) return response;
            if (notAuthFailure != null && await notAuthFailure(response, ct).ConfigureAwait(false)) return response;
            response.Dispose();
            if (!safe || authAttempt > 0)
            {
                sessions.SetState(key, SessionState.HumanVerificationRequired); throw new AuthenticationRequiredException("Phiên mới vẫn bị từ chối. Cần kiểm tra tài khoản trên cổng Thuế.");
            }
            snapshot = await authentication.RecoverUnauthorizedAsync(key, snapshot!.Version, ct).ConfigureAwait(false);
        }
    }
}
