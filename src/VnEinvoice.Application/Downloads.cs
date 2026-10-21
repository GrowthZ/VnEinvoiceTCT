using VnEinvoice.Core.Models;

namespace VnEinvoice.Application;

public enum DownloadStatus { Pending, Downloading, Completed, SkippedExisting, RetryPending, AwaitingAuthentication, Failed, Cancelled }
public enum DownloadErrorCode { None, AuthenticationRequired, CaptchaRequired, RateLimited, NetworkTimeout, ServerUnavailable, InvoiceNotFound, InvalidXml, DiskWriteFailed, PermissionDenied, Unknown }
public sealed class DownloadJob
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public Guid AccountId { get; set; }
    public TaxPortalKind PortalId { get; set; } = TaxPortalKind.EInvoice;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public string StorageRoot { get; set; } = "";
    public bool EnumerationVerified { get; set; }
    public string EnumerationError { get; set; } = "";
    public List<DownloadJobItem> Items { get; set; } = [];
    public string Label => $"{CreatedAt.ToLocalTime():dd/MM/yyyy HH:mm} • {Items.Count} hóa đơn";
}
public sealed class DownloadJobItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string JobId { get; set; } = "";
    public Guid AccountId { get; set; }
    public string Identity { get; set; } = "";
    public InvoiceMetadata Invoice { get; set; } = new();
    public InvoiceDirection Direction => Invoice.Direction;
    public DownloadStatus Status { get; set; }
    public int AttemptCount { get; set; }
    public string FilePath { get; set; } = "";
    public string Sha256 { get; set; } = "";
    public DownloadErrorCode ErrorCode { get; set; }
    public string Error { get; set; } = "";
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public bool Successful => Status is DownloadStatus.Completed or DownloadStatus.SkippedExisting;
    public string StatusLabel => Status switch
    {
        DownloadStatus.Pending => "Đang chờ", DownloadStatus.Downloading => "Đang tải", DownloadStatus.Completed => "Đã tải",
        DownloadStatus.SkippedExisting => "Đã có file hợp lệ", DownloadStatus.RetryPending => "Chờ thử lại", DownloadStatus.AwaitingAuthentication => "Chờ xác thực",
        DownloadStatus.Failed => "Thất bại", _ => "Đã hủy"
    };
}
public sealed record DownloadProgress(int Total, int Downloaded, int Existing, int Downloading, int Failed, int Cancelled, int Remaining, string CurrentInvoice, TimeSpan Elapsed, TimeSpan? EstimatedRemaining, bool EnumerationVerified, string Message)
{
    public double Percent => Total == 0 ? 0 : (Downloaded + Existing + Failed + Cancelled) * 100d / Total;
    public string Summary => $"Tổng {Total} • Đã tải {Downloaded} • Đã có {Existing} • Đang tải {Downloading} • Lỗi {Failed} • Hủy {Cancelled} • Còn {Remaining}";
    public string Timing => $"Đã chạy {Elapsed:hh\\:mm\\:ss}" + (EstimatedRemaining is { } eta ? $" • Ước tính còn {eta:hh\\:mm\\:ss}" : "");
}
public interface IDownloadQueueRepository
{
    Task CreateAsync(DownloadJob job, CancellationToken ct);
    Task SaveItemAsync(DownloadJobItem item, CancellationToken ct);
    Task<List<DownloadJob>> ListAsync(Guid accountId, CancellationToken ct);
}
public interface IBatchDownloadService
{
    Task<DownloadJob> EnqueueAsync(AccountProfile account, DateOnly from, DateOnly to, InvoiceDirection direction, CancellationToken ct);
    Task RunAsync(DownloadJob job, AccountProfile account, IProgress<DownloadProgress>? progress, CancellationToken ct);
    Task ReconcileAsync(DownloadJob job, AccountProfile account, CancellationToken ct);
    Task CancelAsync(DownloadJob job, CancellationToken ct);
    Task RetryFailedAsync(DownloadJob job, CancellationToken ct);
}
public sealed class DownloadException(DownloadErrorCode code, string message) : Exception(message)
{
    public DownloadErrorCode Code { get; } = code;
}
