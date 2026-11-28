using System.Globalization;
using System.Text;

namespace VnEinvoice.Application;

/// <summary>
/// Thông tin tra cứu hóa đơn gốc đọc từ XML/JSON hóa đơn: MST tổ chức cung cấp giải pháp (MSTTCGP), MST người bán,
/// các trường "thông tin khác" (TTKhac) như Mã tra cứu, Mã số bí mật, Fkey, Link tra cứu.
/// </summary>
public sealed class InvoiceLookupData(string providerTaxCode, string sellerTaxCode, IEnumerable<KeyValuePair<string, string>> fields)
{
    private readonly Dictionary<string, string> fields = fields.Where(f => f.Value.Trim().Length > 0)
        .GroupBy(f => Normalize(f.Key)).ToDictionary(g => g.Key, g => g.First().Value.Trim());
    public string ProviderTaxCode { get; } = providerTaxCode.Trim();
    public string SellerTaxCode { get; } = sellerTaxCode.Trim();
    public IReadOnlyDictionary<string, string> Fields => fields;
    /// <summary>Giá trị của trường đầu tiên có trong hóa đơn theo thứ tự ưu tiên; so khớp không phân biệt hoa thường, dấu cách, dạng Unicode.</summary>
    public string? Field(IEnumerable<string> names) => names.Select(n => fields.GetValueOrDefault(Normalize(n))).FirstOrDefault(v => v != null);
    public static string Normalize(string name) => new string(name.Normalize(NormalizationForm.FormC).Where(c => !char.IsWhiteSpace(c) && c != '_').ToArray()).ToLower(CultureInfo.GetCultureInfo("vi-VN"));
}

/// <summary>Một trang tra cứu hóa đơn gốc của nhà cung cấp (NCC), đã đối chiếu trang công khai.</summary>
public sealed record LookupProvider(
    string Key, string Name, IReadOnlyList<string> TaxCodes, IReadOnlyList<string> CodeFields, string StartUrl,
    IReadOnlyList<string> Hosts, string FillScript, bool AutoSubmit, IReadOnlyList<string> PdfPaths, string UserHint)
{
    /// <summary>Host thuộc NCC: trùng hẳn hoặc là subdomain của một host trong danh sách.</summary>
    public bool OwnsHost(string host) => Hosts.Any(h => host.Equals(h, StringComparison.OrdinalIgnoreCase) || host.EndsWith("." + h, StringComparison.OrdinalIgnoreCase));
}

/// <summary>Yêu cầu mở trang tra cứu cho một hóa đơn cụ thể.</summary>
public sealed record LookupRequest(LookupProvider Provider, string SellerTaxCode, string Code, Uri StartUrl);

public static class LookupProviders
{
    // Tự điền ô nhập của React/Angular: gán bằng setter gốc rồi phát sự kiện input/change để form nhận giá trị.
    private const string FillHelper = """
        (async (args) => {
          const wait = async (sel) => { for (let i = 0; i < 50; i++) { const e = document.querySelector(sel); if (e) return e; await new Promise(r => setTimeout(r, 200)); } return null; };
          const set = (e, v) => { const p = Object.getPrototypeOf(e); const d = Object.getOwnPropertyDescriptor(p, 'value'); d.set.call(e, v); e.dispatchEvent(new Event('input', { bubbles: true })); e.dispatchEvent(new Event('change', { bubbles: true })); e.dispatchEvent(new Event('blur', { bubbles: true })); };
          const filled = [];
          for (const [sel, val] of args.fields) { const e = await wait(sel); if (!e) return 'missing:' + sel; set(e, val); filled.push(sel); }
          if (args.focus) { const f = await wait(args.focus); if (f) f.focus(); }
          if (args.submit) { const b = await wait(args.submit); if (!b) return 'missing:' + args.submit; await new Promise(r => setTimeout(r, 400)); b.click(); return 'submitted'; }
          return 'filled';
        })
        """;

    /// <summary>Đối chiếu JavaScript/HTML công khai 28/11/2026 (docs/API_VERIFICATION.md, mục PDF gốc NCC).</summary>
    public static IReadOnlyList<LookupProvider> All { get; } =
    [
        // Angular; form bắt buộc ô xác thực (28/11/2026 là thanh trượt ghép hình): người dùng hoàn thành rồi bấm Tìm kiếm.
        new("viettel", "Viettel (S-Invoice)", ["0100109106"], ["Mã số bí mật", "Mã bí mật", "Mã tra cứu", "reservationCode"],
            "https://vinvoice.viettel.vn/utilities/invoice-search", ["vinvoice.viettel.vn"], FillHelper, false,
            ["/utility/downloadPDF", "/invoice-v1/downloadPDF"], "Hoàn thành ô xác thực trên trang (kéo thanh trượt ghép hình hoặc tích ô) rồi bấm Tìm kiếm."),
        // React; nhận ?mst=&sbm= trên URL; reCAPTCHA v3 chạy ngầm nên tự bấm Tra cứu.
        new("minvoice", "M-Invoice", ["0106026495"], ["Mã tra cứu", "Mã bảo mật", "Mã số bí mật", "sbm"],
            "https://tracuuhoadon.minvoice.com.vn/?mst={seller}&sbm={code}", ["tracuuhoadon.minvoice.com.vn", "minvoice.com.vn"], FillHelper, true,
            ["/Search/SearchInvoiceCaptcha"], "Trang tự tra cứu. Nếu trang báo lỗi xác thực, bấm Tra cứu lại."),
        // ASP.NET MVC; cổng chung tra theo Fkey (mã nhận hóa đơn), CAPTCHA ảnh do người dùng nhập.
        new("vnpt", "VNPT Invoice", ["0100684378"], ["Fkey", "Mã nhận hóa đơn", "Mã tra cứu", "MaTraCuu"],
            "https://tracuuhoadon.vnpt-invoice.com.vn/", ["vnpt-invoice.com.vn"], FillHelper, false,
            [], "Nhập mã xác thực (CAPTCHA) rồi bấm Tra cứu; trên trang kết quả bấm tải PDF."),
        // Trang tĩnh + jQuery; CAPTCHA chỉ hiện sau nhiều lần nhập sai.
        new("misa", "MISA meInvoice", ["0101243150"], ["Mã tra cứu", "Mã tra cứu hóa đơn", "MaTraCuu", "TransactionID"],
            "https://www.meinvoice.vn/tra-cuu/", ["meinvoice.vn"], FillHelper, true,
            [], "Trang tự tra cứu; bấm tải PDF trên trang kết quả nếu chưa tự lưu."),
    ];

    /// <summary>Ô cần điền theo NCC (selector CSS → giá trị), ô cần focus và nút tra cứu.</summary>
    public static (IReadOnlyList<(string Selector, string Value)> Fields, string? Focus, string? Submit) Form(LookupRequest request) => request.Provider.Key switch
    {
        "viettel" => ([("input[formcontrolname='supplierTaxCode']", request.SellerTaxCode), ("input[formcontrolname='reservationCode']", request.Code)], null, null),
        "minvoice" => ([("#taxCode", request.SellerTaxCode), ("#checkCode", request.Code)], null, "form.search-page__form button[type='submit']"),
        "vnpt" => ([("#strFkey", request.Code)], "#captch", null),
        "misa" => ([("#txtCode", request.Code)], null, "#btnSearchInvoice"),
        _ => ([], null, null)
    };

    /// <summary>NCC theo MSTTCGP (bỏ hậu tố chi nhánh -xxx); thiếu MSTTCGP thì theo host của "Link tra cứu" trong hóa đơn.</summary>
    public static LookupProvider? Find(InvoiceLookupData data)
    {
        var tax = data.ProviderTaxCode.Split('-')[0];
        var byTax = All.FirstOrDefault(p => tax.Length > 0 && p.TaxCodes.Contains(tax));
        if (byTax != null) return byTax;
        foreach (var value in data.Fields.Values)
            if (Uri.TryCreate(value, UriKind.Absolute, out var link) && link.Scheme == Uri.UriSchemeHttps && All.FirstOrDefault(p => p.OwnsHost(link.Host)) is { } byLink) return byLink;
        return null;
    }

    /// <summary>Lập yêu cầu tra cứu; null kèm lý do nếu NCC chưa hỗ trợ hoặc hóa đơn thiếu mã tra cứu.</summary>
    public static (LookupRequest? Request, string Reason) Plan(InvoiceLookupData data)
    {
        if (Find(data) is not { } provider)
            return (null, data.ProviderTaxCode.Length == 0 ? "Hóa đơn không ghi nhà cung cấp (MSTTCGP)" : $"Chưa hỗ trợ NCC có MST {data.ProviderTaxCode}");
        var code = data.Field(provider.CodeFields);
        if (string.IsNullOrWhiteSpace(code)) return (null, $"Hóa đơn {provider.Name} không có mã tra cứu");
        if (data.SellerTaxCode.Length == 0) return (null, "Thiếu MST người bán");
        var url = provider.StartUrl.Replace("{seller}", Uri.EscapeDataString(data.SellerTaxCode)).Replace("{code}", Uri.EscapeDataString(code.Trim()));
        return (new(provider, data.SellerTaxCode, code.Trim(), new Uri(url)), "");
    }

    /// <summary>
    /// Phản hồi được coi là PDF gốc: host thuộc NCC, nội dung bắt đầu bằng %PDF-, và (nếu NCC có khai báo) đúng đường dẫn API trả PDF.
    /// Trang trợ giúp/biểu mẫu PDF khác của NCC không bị lưu nhầm.
    /// </summary>
    public static bool IsInvoicePdf(LookupProvider provider, Uri source, ReadOnlySpan<byte> content)
    {
        if (source.Scheme is not ("https" or "blob")) return false;
        var host = source.Scheme == "blob" && Uri.TryCreate(source.AbsolutePath, UriKind.Absolute, out var inner) ? inner.Host : source.Host;
        if (!provider.OwnsHost(host)) return false;
        if (content.Length < 64 || !content.StartsWith("%PDF-"u8)) return false;
        return source.Scheme == "blob" || provider.PdfPaths.Count == 0 || provider.PdfPaths.Any(p => source.AbsolutePath.Contains(p, StringComparison.OrdinalIgnoreCase));
    }
}
