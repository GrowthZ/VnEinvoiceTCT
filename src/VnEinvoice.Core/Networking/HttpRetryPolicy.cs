using System.Net;

namespace VnEinvoice.Core.Networking;

public sealed class HttpRetryPolicy(int maxRetries = 3, TimeSpan? baseDelay = null, Func<TimeSpan, CancellationToken, Task>? delay = null, Func<double>? jitter = null)
{
    private readonly Func<TimeSpan, CancellationToken, Task> wait = delay ?? Task.Delay;
    public static bool IsTransient(HttpStatusCode status) => status is HttpStatusCode.RequestTimeout or HttpStatusCode.InternalServerError or HttpStatusCode.BadGateway or HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout;
    public static TimeSpan? RetryAfter(HttpResponseMessage response)
    {
        var header = response.Headers.RetryAfter;
        var value = header?.Delta ?? (header?.Date is { } date ? date - DateTimeOffset.UtcNow : null);
        return value < TimeSpan.Zero ? TimeSpan.Zero : value;
    }
    public async Task<HttpResponseMessage> ExecuteAsync(Func<CancellationToken, Task<HttpResponseMessage>> send, bool safe, CancellationToken ct)
    {
        for (var attempt = 0; ; attempt++)
        {
            ct.ThrowIfCancellationRequested(); TimeSpan? retryAfter = null;
            try
            {
                var response = await send(ct).ConfigureAwait(false);
                if (!safe || attempt >= maxRetries || !(IsTransient(response.StatusCode) || response.StatusCode == HttpStatusCode.TooManyRequests)) return response;
                retryAfter = RetryAfter(response); response.Dispose();
            }
            catch (HttpRequestException) when (safe && attempt < maxRetries && !ct.IsCancellationRequested) { }
            catch (OperationCanceledException) when (safe && attempt < maxRetries && !ct.IsCancellationRequested) { }
            var backoff = TimeSpan.FromMilliseconds((baseDelay ?? TimeSpan.FromSeconds(2)).TotalMilliseconds * Math.Pow(2, attempt) + (jitter ?? Random.Shared.NextDouble)() * 250);
            await wait(retryAfter > backoff ? retryAfter.Value : backoff, ct).ConfigureAwait(false);
        }
    }
}
