namespace VnEinvoice.Core.Networking;

public sealed class CircuitOpenException(TimeSpan retryIn) : Exception("Cổng Thuế tạm không ổn định; hàng đợi đang chờ phục hồi.")
{
    public TimeSpan RetryIn { get; } = retryIn;
}
public sealed class PortalCircuitBreaker(int threshold = 5, TimeSpan? breakDuration = null)
{
    private readonly object sync = new();
    private int failures;
    private DateTimeOffset openUntil;
    private bool probe;
    public string Health { get { lock (sync) return openUntil > DateTimeOffset.UtcNow || probe ? "Tạm ngừng kết nối" : failures > 0 ? "Kết nối suy giảm" : "Sẵn sàng"; } }
    public void BeforeRequest()
    {
        lock (sync)
        {
            if (openUntil > DateTimeOffset.UtcNow) throw new CircuitOpenException(openUntil - DateTimeOffset.UtcNow);
            if (failures >= threshold)
            {
                if (probe) throw new CircuitOpenException(TimeSpan.FromSeconds(1));
                probe = true;
            }
        }
    }
    public void Success() { lock (sync) { failures = 0; probe = false; openUntil = default; } }
    public void Failure() { lock (sync) { probe = false; if (++failures >= threshold) openUntil = DateTimeOffset.UtcNow + (breakDuration ?? TimeSpan.FromSeconds(30)); } }
    public void ReleaseProbe() { lock (sync) probe = false; }
}
