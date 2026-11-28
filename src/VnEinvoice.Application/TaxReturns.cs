namespace VnEinvoice.Application;

/// <summary>
/// Một hồ sơ trên trang "Tra cứu hồ sơ đã nộp trên DVC" của dichvucong.gdt.gov.vn. TransactionId là mã hồ sơ của cổng
/// (ví dụ G12.18-261012-00097884). Trạng thái giữ nguyên chữ của cổng tại thời điểm tra cứu.
/// </summary>
public sealed record TaxReturnListItem(
    string TransactionId, string Procedure, string FormName, string Period, string FilingKind, int SubmissionCount, int SupplementNumber,
    DateTime? SubmittedAt, string TaxOffice, string PortalStatus)
{
    public string FormCode => TaxReturnText.FormCode(FormName);
}

/// <summary>Thông báo của cơ quan thuế gắn với một hồ sơ (tiếp nhận, xác nhận, chấp nhận…).</summary>
public sealed record TaxNoticeItem(string Id, string Title, DateTime? SentAt);

/// <summary>File tải từ cổng; phần mở rộng đã được lọc theo danh sách cho phép.</summary>
public sealed record PortalFile(string Extension, byte[] Content);

public sealed record TaxReturnSearchPage(IReadOnlyList<TaxReturnListItem> Items, int Page, int TotalPages, int TotalRecords);

/// <summary>Tệp đi kèm một tờ khai đã lưu: phụ lục (bản tra cứu cũ) hoặc thông báo của cơ quan thuế.</summary>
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
    /// <summary>Cổng dịch vụ công: "Khoảng thời gian tìm kiếm không được quá 30 ngày" (đến − từ ≤ 30 ngày, tức tối đa một tháng).</summary>
    public const int MaxSearchDays = 30;

    /// <summary>
    /// Mã mẫu trong tên tờ khai của cổng. Dịch vụ công: "04/GTGT - TỜ KHAI…" → "04/GTGT". Thuế điện tử (bản cũ): "04/GTGT-TỜ KHAI…" → "04/GTGT",
    /// "B01A-TM_TT133-Thuyết minh…" → "B01A-TM_TT133". Mã không có khoảng trắng và chỉ gồm ký tự ASCII; phần tên tiếng Việt thì có.
    /// </summary>
    public static string FormCode(string formName)
    {
        var name = formName.Trim();
        var spaced = name.IndexOf(" - ", StringComparison.Ordinal);
        if (spaced > 0 && IsCode(name[..spaced])) return name[..spaced];
        var parts = name.Split('-');
        var code = new List<string>();
        foreach (var part in parts)
        {
            if (!IsCode(part)) break;
            code.Add(part);
        }
        return code.Count == 0 || code.Count == parts.Length ? name : string.Join("-", code);
    }
    private static bool IsCode(string part) => part.Length > 0 && !part.Any(c => char.IsWhiteSpace(c) || c > 127);

    /// <summary>Bộ lọc mặc định: tháng đầu của quý hiện tại (hạn nộp tờ khai quý trước rơi vào tháng này).</summary>
    public static (DateOnly From, DateOnly To) DefaultSearchMonth(DateOnly today)
    {
        var from = new DateOnly(today.Year, (today.Month - 1) / 3 * 3 + 1, 1);
        return (from, MonthEnd(from));
    }

    /// <summary>Ngày cuối tháng của ngày bắt đầu: chọn "từ ngày" thì "đến ngày" tự về cuối tháng đó.</summary>
    public static DateOnly MonthEnd(DateOnly from) => new(from.Year, from.Month, DateTime.DaysInMonth(from.Year, from.Month));
}
