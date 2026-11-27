namespace VnEinvoice.Application;

/// <summary>Phụ lục/bảng kê nộp kèm tờ khai (dòng "1.1" trên trang Tra cứu tờ khai của Thuế điện tử).</summary>
public sealed record TaxReturnAttachment(string Id, string Name, DateTime? SubmittedAt);

/// <summary>
/// Một tờ khai trên trang "Tra cứu tờ khai" của Thuế điện tử. Trạng thái giữ nguyên chữ của cổng tại thời điểm tra cứu;
/// không suy ra trạng thái từ việc có/không có file.
/// </summary>
public sealed record TaxReturnListItem(
    string TransactionId, string FormName, string Period, string FilingKind, int SubmissionCount, int SupplementNumber,
    DateTime? SubmittedAt, string TaxOffice, string PortalStatus, bool HasFile, IReadOnlyList<TaxReturnAttachment> Attachments)
{
    public string FormCode => TaxReturnText.FormCode(FormName);
}

/// <summary>Thông báo của cơ quan thuế gắn với một tờ khai (tiếp nhận, chấp nhận, không chấp nhận…).</summary>
public sealed record TaxNoticeItem(string Id, string Number, string Title, DateTime? SentAt);

/// <summary>File tải từ cổng; phần mở rộng đã được lọc theo danh sách cho phép.</summary>
public sealed record PortalFile(string Extension, byte[] Content);

public sealed record TaxReturnSearchPage(IReadOnlyList<TaxReturnListItem> Items, int Page, int TotalPages, int TotalRecords);

/// <summary>Tệp đi kèm một tờ khai đã lưu: phụ lục hoặc thông báo của cơ quan thuế.</summary>
public sealed class FilingDocument
{
    public const string Attachment = "Phụ lục";
    public const string Notice = "Thông báo";
    public string Kind { get; set; } = "";
    public string Id { get; set; } = "";
    public string Number { get; set; } = "";
    public string Title { get; set; } = "";
    public DateTime? Date { get; set; }
    public string Path { get; set; } = "";
}

public static class TaxReturnText
{
    /// <summary>
    /// Mã mẫu trong tên tờ khai của cổng: "04/GTGT-TỜ KHAI…" → "04/GTGT", "05/KK-TNCN-Tờ khai…" → "05/KK-TNCN",
    /// "B01A-TM_TT133-Thuyết minh…" → "B01A-TM_TT133". Mã không có khoảng trắng và chỉ gồm ký tự ASCII; phần tên tiếng Việt thì có.
    /// </summary>
    public static string FormCode(string formName)
    {
        var parts = formName.Trim().Split('-');
        var code = new List<string>();
        foreach (var part in parts)
        {
            if (part.Length == 0 || part.Any(c => char.IsWhiteSpace(c) || c > 127)) break;
            code.Add(part);
        }
        return code.Count == 0 || code.Count == parts.Length ? formName.Trim() : string.Join("-", code);
    }

    /// <summary>
    /// Cổng chỉ cho tra theo ngày nộp tối đa 1 năm mỗi lần ("Khoảng thời gian không lớn hơn 1 năm"; kiểm tra yyyyMMdd đến − từ ≤ 10000).
    /// Chia [from, to] thành các khoảng liền nhau, mỗi khoảng kết thúc trước cùng ngày năm sau.
    /// </summary>
    public static IReadOnlyList<(DateOnly From, DateOnly To)> SearchWindows(DateOnly from, DateOnly to)
    {
        var windows = new List<(DateOnly, DateOnly)>();
        for (var start = from; start <= to;)
        {
            var end = start.AddYears(1).AddDays(-1);
            if (end > to) end = to;
            windows.Add((start, end));
            start = end.AddDays(1);
        }
        return windows;
    }
}
