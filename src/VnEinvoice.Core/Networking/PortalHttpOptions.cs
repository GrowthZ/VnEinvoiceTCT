namespace VnEinvoice.Core.Networking;

public sealed class PortalHttpOptions
{
    /// <summary>Chỉ gọi tới domain đã cấu hình và được phép sử dụng.</summary>
    public required Uri BaseUri { get; init; }
    public int MaxRetries { get; init; } = 3;
    public TimeSpan RetryDelay { get; init; } = TimeSpan.FromSeconds(2);
    public TimeSpan MinimumRequestInterval { get; init; } = TimeSpan.FromMilliseconds(300);
    public TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(30);
    /// <summary>Số request đồng thời tối đa của một AccountId (MST); các MST khác vẫn độc lập.</summary>
    public int MaxConcurrentRequestsPerAccount { get; init; } = 1;

    internal void Validate()
    {
        if (!BaseUri.IsAbsoluteUri || BaseUri.Scheme != Uri.UriSchemeHttps)
            throw new ArgumentException("BaseUri phải là HTTPS tuyệt đối.", nameof(BaseUri));
        if (!string.IsNullOrEmpty(BaseUri.Query) || !string.IsNullOrEmpty(BaseUri.Fragment))
            throw new ArgumentException("BaseUri không được chứa query/fragment.", nameof(BaseUri));
        if (MaxRetries is < 0 or > 10)
            throw new ArgumentOutOfRangeException(nameof(MaxRetries));
        if (MaxConcurrentRequestsPerAccount is < 1 or > 8)
            throw new ArgumentOutOfRangeException(nameof(MaxConcurrentRequestsPerAccount));
        if (RetryDelay < TimeSpan.Zero || MinimumRequestInterval < TimeSpan.Zero || Timeout <= TimeSpan.Zero)
            throw new ArgumentException("Khoảng thời gian retry/throttle/timeout không hợp lệ.");
    }
}
