using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using VnEinvoice.Application;

namespace VnEinvoice.Infrastructure;

/// <summary>
/// Đọc các trang HTML server-render của dichvucong.gdt.gov.vn và thuedientu.gdt.gov.vn (khung IBM dse_*).
/// Cấu trúc đối chiếu trang thật 28/11/2026; xem docs/API_VERIFICATION.md mục "Tờ khai thuế".
/// </summary>
public static partial class EtaxHtml
{
    public sealed record HtmlForm(string Action, Dictionary<string, string> Fields);
    public sealed record Paging(int Page, int TotalPages, int TotalRecords);

    /// <summary>Form theo id (id='x' hoặc id="x") cùng các input hidden của nó.</summary>
    public static HtmlForm? Form(string html, string id)
    {
        var match = Regex.Match(html, $"""<form\b[^>]*\bid\s*=\s*['"]{Regex.Escape(id)}['"][^>]*>(.*?)</form>""", RegexOptions.Singleline | RegexOptions.IgnoreCase);
        if (!match.Success) return null;
        var action = Attribute(match.Value[..match.Value.IndexOf('>')], "action") ?? "";
        var fields = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (Match input in InputTag().Matches(Regex.Replace(match.Groups[1].Value, "<!--.*?-->", "", RegexOptions.Singleline)))
        {
            if (!string.Equals(Attribute(input.Value, "type"), "hidden", StringComparison.OrdinalIgnoreCase)) continue;
            if (Attribute(input.Value, "name") is { Length: > 0 } name) fields[name] = Attribute(input.Value, "value") ?? "";
        }
        return new(WebUtility.HtmlDecode(action), fields);
    }

    /// <summary>Trang chuyển tiếp chỉ gồm <c>window.location.href = '...'</c>.</summary>
    public static string? ScriptRedirect(string html)
    {
        var match = Regex.Match(html, @"window\.location\.href\s*=\s*'([^']+)'");
        return match.Success ? match.Groups[1].Value : null;
    }

    /// <summary>Trang tự submit form mainForm; có thể đổi dse_operationName bằng script trước khi submit.</summary>
    public static bool AutoSubmits(string html, string formId) =>
        Regex.IsMatch(html, $"""(getElementById\(\s*["']{Regex.Escape(formId)}["']\s*\)|\b{Regex.Escape(formId)})\.submit\(\)""");

    public static string? OperationOverride(string html, string formId)
    {
        var match = Regex.Match(html, $"""\b{Regex.Escape(formId)}\.dse_operationName\.value\s*=\s*"([A-Za-z0-9_]+)"\s*;""");
        return match.Success ? match.Groups[1].Value : null;
    }

    /// <summary>eTax chuyển sang timeout.jsp khi dse_sessionId không còn hiệu lực.</summary>
    public static bool IsSessionTimeout(string html) => html.Contains("/jsp/timeout.jsp", StringComparison.OrdinalIgnoreCase);

    /// <summary>Tải tờ khai/thông báo không có tệp: cổng trả lại trang tra cứu với <c>chkFile = '1'</c> ("Không tìm thấy tệp").</summary>
    public static bool IsFileMissing(string html) => Regex.IsMatch(html, @"chkFile\s*=\s*'1'");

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

    public static Paging? PageInfo(string html)
    {
        var match = Regex.Match(html, @"Trang\s*(\d+)\s*/\s*<b>\s*(\d+)\s*</b>\.\s*Có\s*<b>\s*(\d+)\s*</b>\s*bản ghi");
        return match.Success ? new(int.Parse(match.Groups[1].Value), int.Parse(match.Groups[2].Value), int.Parse(match.Groups[3].Value)) : null;
    }

    /// <summary>URL chuyển trang của bảng phân trang (<c>var aGotoURL = '...'</c>); thêm "&amp;pn=N".</summary>
    public static string? GotoUrl(string html)
    {
        var match = Regex.Match(html, @"var\s+aGotoURL\s*=\s*'([^']+)'");
        return match.Success ? match.Groups[1].Value : null;
    }

    public static bool HasNoReturns(string html) => html.Contains("Chưa có tờ khai nào được gửi thỏa mãn điều kiện tra cứu", StringComparison.Ordinal);

    /// <summary>
    /// Bảng kết quả Tra cứu tờ khai (tbody#allResultTableBody). Dòng chính: STT nguyên; dòng con "1.1" là phụ lục của tờ khai liền trên.
    /// Bảng có cột &lt;td&gt; nằm trong comment HTML nên phải bỏ comment trước khi tách ô.
    /// </summary>
    public static List<TaxReturnListItem> ReturnRows(string html)
    {
        var body = Regex.Match(html, """<tbody\b[^>]*id\s*=\s*["']allResultTableBody["'][^>]*>(.*?)</tbody>""", RegexOptions.Singleline | RegexOptions.IgnoreCase);
        if (!body.Success)
        {
            if (HasNoReturns(html)) return [];
            throw new InvalidDataException("Cấu trúc trang Tra cứu tờ khai đã thay đổi. Chưa lưu dữ liệu; vui lòng tra cứu trực tiếp trên Thuế điện tử.");
        }
        var result = new List<TaxReturnListItem>();
        var attachments = new List<TaxReturnAttachment>();
        TaxReturnListItem? current = null;
        void Flush() { if (current != null) result.Add(current with { Attachments = attachments.ToList() }); attachments.Clear(); }
        foreach (var cells in Rows(body.Groups[1].Value))
        {
            if (cells.Count < 12) throw new InvalidDataException("Bảng Tra cứu tờ khai thiếu cột so với mẫu đã kiểm tra. Chưa lưu dữ liệu.");
            var stt = Text(cells[0]);
            if (stt.Contains('.'))
            {
                if (current == null) continue;
                if (OnClickId(cells[2], "downloadBke") is { } id) attachments.Add(new(id, Text(cells[2]), Date(Text(cells[7]))));
                continue;
            }
            Flush();
            var transaction = Text(cells[1]);
            if (!IsId(transaction)) throw new InvalidDataException("Mã giao dịch trên cổng không đúng định dạng số. Chưa lưu dữ liệu.");
            current = new(transaction, Text(cells[2]), Text(cells[3]), Text(cells[4]), Int(Text(cells[5])), Int(Text(cells[6])), Date(Text(cells[7])),
                Text(cells[9]), Text(cells[10]), OnClickId(cells[2], "downloadTkhai") == transaction, []);
        }
        Flush();
        return result;
    }

    /// <summary>Bảng thông báo của một tờ khai (table#tbl_tracuu); số thông báo là link downloadFile('id').</summary>
    public static List<TaxNoticeItem> NoticeRows(string html)
    {
        var table = Regex.Match(html, """<table\b[^>]*id\s*=\s*["']tbl_tracuu["'][^>]*>(.*?)</table>""", RegexOptions.Singleline | RegexOptions.IgnoreCase);
        if (!table.Success) throw new InvalidDataException("Cấu trúc trang thông báo của tờ khai đã thay đổi. Chưa tải thông báo.");
        var body = Regex.Match(table.Groups[1].Value, "<tbody[^>]*>(.*?)</tbody>", RegexOptions.Singleline | RegexOptions.IgnoreCase);
        var notices = new List<TaxNoticeItem>();
        foreach (var cells in Rows(body.Success ? body.Groups[1].Value : ""))
        {
            if (cells.Count < 4 || OnClickId(cells[1], "downloadFile") is not { } id) continue;
            notices.Add(new(id, Text(cells[1]), Text(cells[2]), Date(Text(cells[3]))));
        }
        return notices;
    }

    public static string Text(string html) =>
        WhiteSpace().Replace(WebUtility.HtmlDecode(Regex.Replace(html, "<[^>]*>", " ")), " ").Trim();

    public static bool IsId(string value) => value.Length is > 0 and <= 30 && value.All(char.IsAsciiDigit);

    private static IEnumerable<List<string>> Rows(string html)
    {
        var clean = Regex.Replace(html, "<!--.*?-->", "", RegexOptions.Singleline);
        foreach (Match row in Regex.Matches(clean, "<tr\\b[^>]*>(.*?)</tr>", RegexOptions.Singleline | RegexOptions.IgnoreCase))
            yield return Regex.Matches(row.Groups[1].Value, "<td\\b[^>]*>(.*?)</td>", RegexOptions.Singleline | RegexOptions.IgnoreCase).Select(m => m.Groups[1].Value).ToList();
    }
    private static string? OnClickId(string cell, string function)
    {
        var match = Regex.Match(cell, $@"\b{Regex.Escape(function)}\('([^']*)'\)");
        return match.Success && IsId(match.Groups[1].Value) ? match.Groups[1].Value : null;
    }
    private static int Int(string value) => int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : 0;
    private static DateTime? Date(string value) =>
        DateTime.TryParseExact(value, ["dd/MM/yyyy HH:mm:ss", "dd/MM/yyyy"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;
    private static string? Attribute(string tag, string name)
    {
        var match = Regex.Match(tag, $"""\b{Regex.Escape(name)}\s*=\s*(?:"([^"]*)"|'([^']*)')""", RegexOptions.IgnoreCase);
        return match.Success ? WebUtility.HtmlDecode(match.Groups[1].Success ? match.Groups[1].Value : match.Groups[2].Value) : null;
    }
    [GeneratedRegex("<input\\b[^>]*>", RegexOptions.IgnoreCase)] private static partial Regex InputTag();
    [GeneratedRegex("\\s+")] private static partial Regex WhiteSpace();
}
