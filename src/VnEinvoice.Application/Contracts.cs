using VnEinvoice.Core.Models;

namespace VnEinvoice.Application;

public sealed class StoredInvoice
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public InvoiceDirection Direction { get; set; }
    public string Hash { get; set; } = "";
    public string Schema { get; set; } = "";
    public string ReviewReason { get; set; } = "";
    public List<string> MissingFields { get; set; } = [];
    public InvoiceDetail Detail { get; set; } = new();
    public bool IncludedInTotals => Detail.Status == InvoiceLifecycleStatus.Original && ReviewReason.Length == 0 && string.IsNullOrEmpty(Detail.RelatedInvoiceKey);
}

public sealed class BatchJob
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public Guid AccountId { get; set; }
    public string Kind { get; set; } = "ImportXml";
    public SyncJobStatus Status { get; set; }
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
    public List<JobFile> Files { get; set; } = [];
    public int Completed => Files.Count(f => f.Done);
    public int Failed => Files.Count(f => f.Error.Length > 0);
    public string Summary => $"{Completed}/{Files.Count} hoàn thành • {Failed} lỗi";
    public string StatusLabel => Status switch
    {
        SyncJobStatus.Pending => "Đang chờ", SyncJobStatus.Running => "Đang chạy", SyncJobStatus.Completed => "Hoàn thành",
        SyncJobStatus.PartiallyCompleted => "Hoàn thành một phần", SyncJobStatus.Failed => "Thất bại", _ => "Đã hủy / bị ngắt"
    };
    public string KindLabel => Kind == "ImportXml" ? "Nhập XML" : "Xuất Excel";
}
public sealed class JobFile
{
    public string Path { get; set; } = "";
    public bool Done { get; set; }
    public string Error { get; set; } = "";
}
public sealed record JobProgress(string Message, int Current, int Total);
public sealed record AccountImportRow(int Row, string TaxCode, string Name, string Address, string Error, bool Duplicate);
public sealed class FilingRecord
{
    public const string OfflineSource = "Offline";
    /// <summary>Tra cứu cũ qua Thuế điện tử (đến 0.6.x); chỉ còn để hiển thị dữ liệu đã lưu.</summary>
    public const string EtaxSource = "eTax";
    /// <summary>Tra cứu hồ sơ đã nộp trên dichvucong.gdt.gov.vn.</summary>
    public const string DvcSource = "DVC";
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public Guid AccountId { get; set; }
    public string Code { get; set; } = "";
    public string Period { get; set; } = "";
    /// <summary>Offline: trạng thái người dùng tự ghi. eTax: nguyên văn trạng thái trên cổng lúc <see cref="CheckedAtUtc"/>.</summary>
    public string Status { get; set; } = "Chưa xác minh";
    public string Path { get; set; } = "";
    /// <summary>Khóa duy nhất trong doanh nghiệp: SHA-256 file (offline), "DVC-" + mã hồ sơ (dịch vụ công) hoặc "ETAX-" + mã giao dịch (bản cũ).</summary>
    public string Hash { get; set; } = "";
    public string Source { get; set; } = OfflineSource;
    public string TransactionId { get; set; } = "";
    public string FormName { get; set; } = "";
    public string FilingKind { get; set; } = "";
    public int SubmissionCount { get; set; }
    public int SupplementNumber { get; set; }
    public DateTime? SubmittedAt { get; set; }
    public string TaxOffice { get; set; } = "";
    /// <summary>Cổng có nút tải tệp tờ khai cho dòng này (một số tờ khai như 05/QTT-TNCN không có).</summary>
    public bool PortalHasFile { get; set; }
    public DateTime? CheckedAtUtc { get; set; }
    public List<FilingDocument> Documents { get; set; } = [];
    public static string DvcKey(string dossierId) => "DVC-" + dossierId;
    /// <summary>Thông tin và trạng thái lấy từ cổng, không do người dùng nhập.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public bool FromPortal => Source is EtaxSource or DvcSource;
}
public sealed class MisaMapping
{
    public string PartnerTaxCode { get; set; } = "";
    public string CustomerCode { get; set; } = "";
    public string SupplierCode { get; set; } = "";
    public string ProductCode { get; set; } = "";
    public string DebitAccount { get; set; } = "";
    public string CreditAccount { get; set; } = "";
}
public interface IWorkspaceStore
{
    Task<List<AccountProfile>> AccountsAsync(CancellationToken ct = default);
    Task SaveAccountsAsync(IEnumerable<AccountProfile> accounts, CancellationToken ct = default);
    Task DeleteAccountAsync(Guid id, CancellationToken ct = default);
    Task<List<StoredInvoice>> InvoicesAsync(Guid accountId, CancellationToken ct = default);
    Task<bool> SaveInvoiceAsync(StoredInvoice invoice, CancellationToken ct = default);
    Task SaveJobAsync(BatchJob job, CancellationToken ct = default);
    Task<List<BatchJob>> JobsAsync(CancellationToken ct = default);
}
public interface IXmlInvoiceParser
{
    StoredInvoice Parse(byte[] bytes, AccountProfile account);
}
public interface IInvoiceStorage
{
    Task<string> StoreXmlAsync(byte[] bytes, StoredInvoice invoice, string taxCode, CancellationToken ct);
}
