namespace VnEinvoice.Core.Models;

public enum InvoiceDirection { Incoming, Outgoing }
public enum InvoiceLifecycleStatus { Unknown, Original, Replaced, Adjusted, Cancelled }

/// <summary>Metadata lấy từ provider; mapping JSON sẽ được quyết định khi xác minh API.</summary>
public sealed class InvoiceMetadata
{
    public string Id { get; set; } = string.Empty;
    public Guid AccountId { get; set; }
    public InvoiceDirection Direction { get; set; }
    public string InvoiceNumber { get; set; } = string.Empty;
    public string InvoiceSymbol { get; set; } = string.Empty;
    public string InvoiceTemplate { get; set; } = string.Empty;
    public string Origin { get; set; } = string.Empty;
    public DateTime IssueDate { get; set; }
    public string SellerTaxCode { get; set; } = string.Empty;
    public string BuyerTaxCode { get; set; } = string.Empty;
    public string SellerName { get; set; } = string.Empty;
    public string BuyerName { get; set; } = string.Empty;
    public decimal SubTotal { get; set; }
    public decimal TradeDiscount { get; set; }
    public decimal FeeAmount { get; set; }
    public decimal TaxAmount { get; set; }
    public decimal TotalAmount { get; set; }
    public InvoiceLifecycleStatus Status { get; set; } = InvoiceLifecycleStatus.Unknown;
    /// <summary>Nhãn trạng thái (tthai) và kết quả kiểm tra (ttxly) đúng như cổng hiển thị.</summary>
    public string StatusText { get; set; } = string.Empty;
    public string ProcessingText { get; set; } = string.Empty;
    /// <summary>Cổng chỉ cho xuất XML khi hóa đơn có hồ sơ gốc (hsgoc).</summary>
    public bool HasXml { get; set; } = true;
    /// <summary>
    /// HĐ gốc mà hóa đơn thay thế/điều chỉnh này trỏ tới (khhdgoc/shdgoc… của cổng): chỉ có định danh, ngày lập, các bên, không có số tiền.
    /// StatusText của HĐ gốc là "đã bị thay thế" hoặc "đã bị điều chỉnh" theo tính chất của hóa đơn này.
    /// </summary>
    public InvoiceMetadata? Original { get; set; }
    /// <summary>Ghi chú/lý do thay thế, điều chỉnh (gchdgoc).</summary>
    public string OriginalNote { get; set; } = string.Empty;
    /// <summary>MST tổ chức cung cấp giải pháp HĐĐT (msttcgp); rỗng nếu cổng không trả.</summary>
    public string ProviderTaxCode { get; set; } = string.Empty;
}

/// <summary>Hóa đơn sau khi parse XML; giữ liên kết hóa đơn gốc/chỉnh sửa.</summary>
public sealed class InvoiceDetail
{
    public Guid AccountId { get; set; }
    public string? SourceXmlPath { get; set; }
    public string SellerName { get; set; } = string.Empty;
    public string SellerAddress { get; set; } = string.Empty;
    public string SellerTaxCode { get; set; } = string.Empty;
    public string BuyerName { get; set; } = string.Empty;
    public string BuyerAddress { get; set; } = string.Empty;
    public string BuyerTaxCode { get; set; } = string.Empty;
    public string InvoiceSymbol { get; set; } = string.Empty;
    public string InvoiceTemplate { get; set; } = string.Empty;
    public string InvoiceNumber { get; set; } = string.Empty;
    public DateTime IssueDate { get; set; }
    public decimal SubTotal { get; set; }
    public decimal TaxAmount { get; set; }
    public decimal GrandTotal { get; set; }
    public InvoiceLifecycleStatus Status { get; set; } = InvoiceLifecycleStatus.Unknown;
    public string? RelatedInvoiceKey { get; set; }
    public List<InvoiceItem> Items { get; set; } = new();
}

public sealed class InvoiceItem
{
    public int LineNumber { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public string? ProductCode { get; set; }
    public string Unit { get; set; } = string.Empty;
    public decimal Quantity { get; set; }
    public decimal UnitPrice { get; set; }
    public string TaxRate { get; set; } = string.Empty; // 0%, 5%, 8%, 10%, KCT, KKKNT...
    public decimal TotalAmount { get; set; }
    public decimal TaxAmount { get; set; }
    public bool? IsVatReductionEligible { get; set; } // null = chưa được kiểm chứng
}
