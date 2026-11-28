using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using VnEinvoice.Application;

namespace VnEinvoice.Infrastructure;

/// <summary>
/// Đọc các trang HTML server-render (Thymeleaf + htmx) của dichvucong.gdt.gov.vn: trang chủ sau đăng nhập,
/// kết quả "Tra cứu hồ sơ đã nộp trên DVC" và trang chi tiết hồ sơ. Cấu trúc đối chiếu trang thật 28/11/2026,
/// xem docs/API_VERIFICATION.md mục "Tờ khai thuế".
/// </summary>
public static partial class DvcHtml
{
    public sealed record Paging(int Page, int TotalPages, int TotalRecords);
    /// <summary>Trang chi tiết hồ sơ: mã CSRF dùng cho các POST tải tệp, hồ sơ có phải loại Thuế điện tử, danh sách thông báo.</summary>
    public sealed record Dossier(string Csrf, bool FromEtax, List<TaxNoticeItem> Notices);

    public static string? MetaCsrf(string html)
    {
        var tag = Regex.Match(html, """<meta\b[^>]*name\s*=\s*["']csrf-token["'][^>]*>""", RegexOptions.IgnoreCase);
        return tag.Success ? Attribute(tag.Value, "content") : null;
    }

    /// <summary>Đầu trang dichvucong sau đăng nhập: "MST tổ chức: 0100000001" và tên ở span.ten_dn.</summary>
    public static (string TaxCode, string Name)? LoggedInCompany(string html)
    {
        var mst = Regex.Match(html, @"MST tổ chức:\s*([0-9]{10}(?:-[0-9]{3})?)\s*<");
        if (!mst.Success) return null;
        var name = Regex.Match(html, """<span\b[^>]*class\s*=\s*["']ten_dn["'][^>]*>(.*?)</span>""", RegexOptions.Singleline);
        return (mst.Groups[1].Value, name.Success ? Text(name.Groups[1].Value) : "");
    }

    /// <summary>"Trang [input value=1] /<span id="totalPage">1</span> - Tổng số bản ghi: <span>2</span>".</summary>
    public static Paging? PageInfo(string html)
    {
        var input = Regex.Match(html, """<input\b[^>]*\bid\s*=\s*["']gotoPageInput["'][^>]*>""", RegexOptions.IgnoreCase);
        var total = Regex.Match(html, """<span\b[^>]*\bid\s*=\s*["']totalPage["'][^>]*>\s*(\d+)\s*</span>""");
        var records = Regex.Match(html, @"Tổng số bản ghi:\s*<span>\s*(\d+)\s*</span>");
        if (!total.Success || !records.Success) return null;
        var page = input.Success && int.TryParse(Attribute(input.Value, "value"), NumberStyles.None, CultureInfo.InvariantCulture, out var p) ? p : 1;
        return new(page, int.Parse(total.Groups[1].Value, CultureInfo.InvariantCulture), int.Parse(records.Groups[1].Value, CultureInfo.InvariantCulture));
    }

    /// <summary>
    /// Bảng kết quả trong div#table-container. Cột: STT, Thao tác, Mã hồ sơ, Tên TTHC, Tờ khai, Kỳ tính thuế, Loại tờ khai, Lần nộp bổ sung,
    /// Lần nộp, Cơ quan thuế tiếp nhận, Ngày nộp, Trạng thái. Bảng có cột &lt;td&gt; nằm trong comment HTML nên phải bỏ comment trước khi tách ô.
    /// </summary>
    public static List<TaxReturnListItem> DossierRows(string html)
    {
        if (!html.Contains("table-container", StringComparison.Ordinal))
            throw new InvalidDataException("Cấu trúc trang Tra cứu hồ sơ đã thay đổi. Chưa lưu dữ liệu; vui lòng tra cứu trực tiếp trên dichvucong.gdt.gov.vn.");
        var body = Regex.Match(StripComments(html), "<tbody\\b[^>]*>(.*?)</tbody>", RegexOptions.Singleline | RegexOptions.IgnoreCase);
        if (!body.Success)
        {
            if (html.Contains("Không có dữ liệu", StringComparison.Ordinal)) return [];
            throw new InvalidDataException("Cấu trúc trang Tra cứu hồ sơ đã thay đổi. Chưa lưu dữ liệu; vui lòng tra cứu trực tiếp trên dichvucong.gdt.gov.vn.");
        }
        var result = new List<TaxReturnListItem>();
        foreach (var cells in Rows(body.Groups[1].Value))
        {
            if (cells.Count < 12) throw new InvalidDataException("Bảng Tra cứu hồ sơ thiếu cột so với mẫu đã kiểm tra. Chưa lưu dữ liệu.");
            var id = Text(cells[2]);
            if (!IsDossierId(id)) throw new InvalidDataException("Mã hồ sơ trên cổng không đúng định dạng đã kiểm tra. Chưa lưu dữ liệu.");
            result.Add(new(id, Text(cells[3]), Text(cells[4]), Text(cells[5]), Text(cells[6]), Int(Text(cells[8])), Int(Text(cells[7])),
                Date(Text(cells[10]), "dd/MM/yyyy HH:mm", "dd/MM/yyyy HH:mm:ss", "dd/MM/yyyy"), Text(cells[9]), Text(cells[11])));
        }
        return result;
    }

    /// <summary>Trang chi tiết hồ sơ (tchs/files/detail/{mã hồ sơ}): nút "Tải xuống" hồ sơ và modal "Xem thông báo".</summary>
    public static Dossier DossierDetail(string html, string dossierId)
    {
        var download = Regex.Match(html, """<a\b[^>]*onclick\s*=\s*["']downloadHoSo\(this\)[^>]*>""", RegexOptions.IgnoreCase);
        if (!download.Success || Attribute(download.Value, "data-mahoso") != dossierId)
            throw new InvalidDataException("Trang chi tiết hồ sơ không có nút tải hồ sơ như mẫu đã kiểm tra. Chưa tải tệp.");
        var csrf = MetaCsrf(html) ?? throw new InvalidDataException("Trang chi tiết hồ sơ thiếu mã CSRF. Chưa tải tệp.");
        var notices = new List<TaxNoticeItem>();
        var modal = Regex.Match(html, """id\s*=\s*["']modalThongBao["'](.*?)class\s*=\s*["']modal-footer""", RegexOptions.Singleline | RegexOptions.IgnoreCase);
        if (modal.Success)
        {
            foreach (Match notice in Regex.Matches(StripComments(modal.Groups[1].Value),
                """class\s*=\s*["']fw-bold["'][^>]*>(.*?)</div>\s*<div[^>]*>(.*?)</div>.*?(<a\b[^>]*downloadThongBao\(this\)[^>]*>)""", RegexOptions.Singleline | RegexOptions.IgnoreCase))
            {
                var id = Attribute(notice.Groups[3].Value, "data-id") ?? "";
                if (!IsId(id)) throw new InvalidDataException("Mã thông báo trên cổng không đúng định dạng số. Chưa tải thông báo.");
                notices.Add(new(id, Text(notice.Groups[1].Value), Date(Text(notice.Groups[2].Value), "HH:mm dd/MM/yyyy", "HH:mm:ss dd/MM/yyyy", "dd/MM/yyyy")));
            }
        }
        return new(csrf, string.Equals(Attribute(download.Value, "data-is-thue-dien-tu"), "true", StringComparison.OrdinalIgnoreCase), notices);
    }

    public static string Text(string html) =>
        WhiteSpace().Replace(WebUtility.HtmlDecode(Regex.Replace(html, "<[^>]*>", " ")), " ").Trim();

    /// <summary>Mã thông báo: chuỗi số.</summary>
    public static bool IsId(string value) => value.Length is > 0 and <= 30 && value.All(char.IsAsciiDigit);
    /// <summary>Mã hồ sơ dịch vụ công, ví dụ G12.18-261012-00097884; mã giao dịch Thuế điện tử (bản cũ) là chuỗi số. Dùng làm tên thư mục nên chỉ nhận chữ, số, '.', '-'.</summary>
    public static bool IsDossierId(string value) => DossierId().IsMatch(value) && !value.Contains("..", StringComparison.Ordinal);

    private static string StripComments(string html) => Regex.Replace(html, "<!--.*?-->", "", RegexOptions.Singleline);
    private static IEnumerable<List<string>> Rows(string html)
    {
        foreach (Match row in Regex.Matches(html, "<tr\\b[^>]*>(.*?)</tr>", RegexOptions.Singleline | RegexOptions.IgnoreCase))
            yield return Regex.Matches(row.Groups[1].Value, "<td\\b[^>]*>(.*?)</td>", RegexOptions.Singleline | RegexOptions.IgnoreCase).Select(m => m.Groups[1].Value).ToList();
    }
    private static int Int(string value) => int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : 0;
    private static DateTime? Date(string value, params string[] formats) =>
        DateTime.TryParseExact(value, formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;
    private static string? Attribute(string tag, string name)
    {
        var match = Regex.Match(tag, $"""(?<![\w-]){Regex.Escape(name)}\s*=\s*(?:"([^"]*)"|'([^']*)')""", RegexOptions.IgnoreCase);
        return match.Success ? WebUtility.HtmlDecode(match.Groups[1].Success ? match.Groups[1].Value : match.Groups[2].Value) : null;
    }
    [GeneratedRegex("^[A-Za-z0-9][A-Za-z0-9.-]{0,39}$")] private static partial Regex DossierId();
    [GeneratedRegex("\\s+")] private static partial Regex WhiteSpace();
}
