using System.Collections.Concurrent;
using System.Net;

namespace VnEinvoice.Core.Networking;

public interface IRequestRateLimiter
{
    Task<IDisposable> AcquireAsync(SessionKey key, CancellationToken ct);
    void Observe(HttpResponseMessage response);
    bool IsThrottled { get; }
}
/// <summary>Register one instance per provider so all its modules share pacing and quotas.</summary>
public sealed class AdaptiveRequestRateLimiter : IRequestRateLimiter
{
    private readonly SemaphoreSlim global;
    private readonly int accountConcurrency;
    private readonly ConcurrentDictionary<SessionKey, SemaphoreSlim> accounts = new();
    private readonly object sync = new();
    private readonly TimeSpan minimum;
    private TimeSpan interval;
    private DateTimeOffset next, blockedUntil;
    public bool IsThrottled { get { lock (sync) return blockedUntil > DateTimeOffset.UtcNow || interval > minimum; } }
    public AdaptiveRequestRateLimiter(TimeSpan? minimumInterval = null, int globalConcurrency = 2, int accountConcurrency = 1)
    {
        minimum = minimumInterval ?? TimeSpan.FromMilliseconds(300);
        if (minimum < TimeSpan.Zero || globalConcurrency < 1 || globalConcurrency > 8) throw new ArgumentOutOfRangeException(nameof(globalConcurrency));
        if (accountConcurrency < 1 || accountConcurrency > globalConcurrency) throw new ArgumentOutOfRangeException(nameof(accountConcurrency));
        interval = minimum; global = new(globalConcurrency, globalConcurrency); this.accountConcurrency = accountConcurrency;
    }
    public async Task<IDisposable> AcquireAsync(SessionKey key, CancellationToken ct)
    {
        var account = accounts.GetOrAdd(key, _ => new(accountConcurrency, accountConcurrency)); await account.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await global.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                while (true)
                {
                    TimeSpan wait;
                    lock (sync)
                    {
                        var now = DateTimeOffset.UtcNow; var ready = next > blockedUntil ? next : blockedUntil; wait = ready - now;
                        if (wait <= TimeSpan.Zero) { next = now + interval; break; }
                    }
                    await Task.Delay(wait, ct).ConfigureAwait(false);
                }
                return new Lease(global, account);
            }
            catch { global.Release(); throw; }
        }
        catch { account.Release(); throw; }
    }
    public void Observe(HttpResponseMessage response)
    {
        lock (sync)
        {
            if (response.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable)
            {
                interval = TimeSpan.FromMilliseconds(Math.Min(30000, Math.Max(300, interval.TotalMilliseconds * 2)));
                var until = DateTimeOffset.UtcNow + (HttpRetryPolicy.RetryAfter(response) ?? interval);
                if (until > blockedUntil) blockedUntil = until;
            }
            else if (response.IsSuccessStatusCode) interval = TimeSpan.FromMilliseconds(Math.Max(minimum.TotalMilliseconds, interval.TotalMilliseconds * .9));
        }
    }
    private sealed class Lease(SemaphoreSlim global, SemaphoreSlim account) : IDisposable
    {
        private int disposed;
        public void Dispose() { if (Interlocked.Exchange(ref disposed, 1) == 0) { global.Release(); account.Release(); } }
    }
}
