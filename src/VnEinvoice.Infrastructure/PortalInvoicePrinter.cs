using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using QRCoder;

namespace VnEinvoice.Infrastructure;

/// <summary>
/// Dựng lại bản "In hóa đơn" của cổng HĐĐT từ API chi tiết (component ViewInvoice, CSS styles__ViewInvoiceWrap
/// trong chunk 9822 của frontend) rồi in PDF bằng Microsoft Edge chạy ẩn, giống thao tác In → Lưu PDF trên cổng.
/// </summary>
public static class PortalInvoicePrinter
{
    private static readonly CultureInfo Vi = CultureInfo.GetCultureInfo("vi-VN");
    private static readonly Dictionary<string, string> Titles = new() { ["1"] = "HOÁ ĐƠN GIÁ TRỊ GIA TĂNG", ["2"] = "HOÁ ĐƠN BÁN HÀNG", ["3"] = "HÓA ĐƠN BÁN TÀI SẢN CÔNG", ["4"] = "HÓA ĐƠN BÁN HÀNG DỰ TRỮ QUỐC GIA", ["6"] = "PHIẾU XUẤT KHO KIÊM VẬN CHUYỂN NỘI BỘ" };
    private static readonly Dictionary<string, string> LineKinds = new() { ["1"] = "Hàng hóa, dịch vụ", ["2"] = "Khuyến mại", ["3"] = "Chiết khấu thương mại", ["4"] = "Ghi chú, diễn giải", ["5"] = "Hàng hoá đặc trưng" };
    // CSS lấy từ styles__ViewInvoiceWrap / styles__DataItemStyle của cổng; thêm @page và print-color-adjust để nền được in.
    private const string Css = """
        @page{size:A4;margin:8mm}body{margin:0;font-family:'Times New Roman',serif;color:black;-webkit-print-color-adjust:exact;print-color-adjust:exact}
        .wrapper-content-vi{max-width:210mm;padding:20px;padding-bottom:10px;margin:auto;background-repeat:no-repeat;background-position:center;background-size:180%;border:3px double rgba(145,87,21,0.69);line-height:1.5;box-sizing:border-box;font-size:14px}
        .main-title{font-size:20pt;text-align:center;display:block;font-weight:bold;margin:0}
        .day{text-align:center;font-size:13pt;margin:4px 0}.mg-bottom{margin-bottom:8px}
        .top-content{display:flex;justify-content:space-between}.qr{width:80px;height:80px;image-rendering:pixelated}.half{display:flex}.half>div{flex:1}.code-content{display:inline-block}.code-ms{display:flex;font-size:12pt}
        .list-fill-out{list-style:none;padding-inline-start:0;margin:5px 0}.list-fill-out li{font-size:13pt}
        .di{width:100%;display:flex;align-items:flex-start;font-size:13pt}.di-label{white-space:nowrap}.di-value{flex:1;border-bottom:1px dashed #e8e8e8;padding-left:5px;word-break:break-word}
        .res-tb{border-collapse:collapse;border-spacing:0;width:100%;margin:10px 0;min-width:250px}
        .res-tb td{border:1px solid black;padding:6px 4px;vertical-align:baseline}.res-tb td.tx-center{text-align:center;min-width:50px}.res-tb td.tx-right{text-align:right}
        .res-tb th{border:1px solid black;vertical-align:middle;padding:6px 4px}tr{page-break-inside:avoid}.summary{page-break-inside:avoid}
        .ft-sign{padding-top:20px;page-break-inside:avoid}.sign-dx{display:flex;flex-wrap:wrap;justify-content:space-around}.sign-dx h3 p{text-align:center;font-size:13pt;margin:2px 0}.sign-dx h3 p:nth-child(2){font-size:14px;font-weight:normal}
        .fd-end{padding-top:60px;text-align:center}.printed{font-size:10px;text-align:left}
        .sign-box{width:230px;min-height:90px;padding:3px;border:2px solid #23b709;background-repeat:no-repeat;background-position:125px 9px;background-size:70px 60px;margin-top:8px}.sign-box span{color:#23b709;font-size:13px;text-align:left;display:block;font-weight:normal}
        .vip-divide{width:100%;height:0;border-bottom:1px solid rgba(145,87,21,0.69)}
        """;

    public static string RenderHtml(JsonElement d, string? backgroundDataUri, string? signDataUri, DateTime printedAt)
    {
        static string H(string value) => WebUtility.HtmlEncode(value);
        static string Text(JsonElement e, string name) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v)
            ? v.ValueKind switch { JsonValueKind.String => v.GetString()!.Trim(), JsonValueKind.Number => v.GetRawText(), _ => "" } : "";
        // formatCurrencyNumber của cổng: dấu chấm ngăn nghìn, dấu phẩy thập phân, giữ đủ phần lẻ.
        static string Number(JsonElement e, string name) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetDecimal(out var x)
            ? x.ToString("#,##0.############################", Vi) : Text(e, name);
        static IEnumerable<JsonElement> Array(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Array ? v.EnumerateArray() : [];
        static string Field(string label, string value) => $"<div class='di'><span class='di-label'>{H(label)}</span><span class='di-value'>{H(value)}</span></div>";
        static string Item(string label, string value) => $"<li>{Field(label, value)}</li>";
        // Hai ô trên một dòng (Row/Col span=12 của cổng), vd Đơn vị tiền tệ | Tỷ giá, Số bảng kê | Ngày bảng kê.
        static string Pair(string left, string right) => $"<li><div class='half'><div>{left}</div><div>{right}</div></div></li>";
        string Date(string name, string format) => DateTimeOffset.TryParse(Text(d, name), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var t) ? t.ToOffset(TimeSpan.FromHours(7)).ToString(format, CultureInfo.InvariantCulture) : "";
        string Signature(string name)
        {
            // nbcks/nmcks là JSON chứng thư: Subject "CN=..." và SigningTime, như renderCks của cổng.
            var raw = Text(d, name); if (raw.Length == 0) return "<div style='height:50px'></div>";
            string signer = "", time = "";
            try
            {
                using var cert = JsonDocument.Parse(raw);
                signer = Text(cert.RootElement, "Subject").Split(',').Select(p => p.Trim()).FirstOrDefault(p => p.StartsWith("CN=", StringComparison.Ordinal))?[3..] ?? "";
                time = Text(cert.RootElement, "SigningTime");
            }
            catch (JsonException) { }
            return $"<div class='sign-box' style=\"{(signDataUri == null ? "" : $"background-image:url('{signDataUri}')")}\"><span>Signature Valid</span><span>Ký bởi {H(signer)}</span><span>Ký ngày: {H(time)}</span></div>";
        }
        var symbol = Text(d, "khhdon"); var nature = Text(d, "tchat"); var template = Text(d, "khmshdon");
        var html = new StringBuilder($"<!doctype html><html lang='vi'><head><meta charset='utf-8'><meta http-equiv='Content-Security-Policy' content=\"default-src 'none'; style-src 'unsafe-inline'; img-src data:\"><title>{H(template + symbol + "_" + Text(d, "shdon"))}</title><style>{Css}</style></head><body>");
        html.Append($"<div class='wrapper-content-vi' style=\"{(backgroundDataUri == null ? "" : $"background-image:url('{backgroundDataUri}')")}\">");
        var qr = QrDataUri(Text(d, "qrcode"));
        html.Append($"<div class='top-content'>{(qr == null ? "<div></div>" : $"<img class='qr' alt='' src='{qr}'>")}<div class='code-content'><b class='code-ms'>Mẫu số {H(template)}</b><b class='code-ms'>Ký hiệu: {H(Text(d, "lhdon") + symbol)}</b><b class='code-ms'>Số: {H(Text(d, "shdon"))}</b></div></div>");
        html.Append($"<h2 class='main-title'>{H(nature == "4" ? "HÓA ĐƠN CHIẾT KHẤU THƯƠNG MẠI" : Titles.GetValueOrDefault(template, "HÓA ĐƠN"))}</h2><div class='day'>");
        if (nature is "2" or "3")
            html.Append($"<div class='mg-bottom'>{(nature == "2" ? "Thay thế" : "Điều chỉnh")} cho ký hiệu mẫu số hóa đơn <b>{H(Text(d, "khmshdgoc"))}</b>, ký hiệu hóa đơn <b>{H(Text(d, "khhdgoc"))}</b>, số hóa đơn <b>{H(Text(d, "shdgoc"))}</b>{(Date("tdlhdgoc", "dd/MM/yyyy") is { Length: > 0 } original ? $", ngày lập <b>{original}</b>" : "")}</div>");
        html.Append($"Ngày {Date("tdlap", "dd")} tháng {Date("tdlap", "MM")} năm {Date("tdlap", "yyyy")}");
        if (Text(d, "mhdon") is { Length: > 0 } authorityCode) html.Append($"<br>MCCQT: {H(authorityCode)}");
        html.Append("</div><div class='vip-divide'></div><ul class='list-fill-out'>");
        html.Append(Item("Tên người bán:", Text(d, "nbten")) + Item("Mã số thuế:", Text(d, "nbmst")));
        // Ký hiệu có chữ M ở vị trí thứ 4 (/^.{3}M/ trên cổng) là hóa đơn khởi tạo từ máy tính tiền.
        var cashRegister = symbol.Length > 3 && symbol[3] == 'M'; var version = Text(d, "pban");
        if (Text(d, "mhso") is { Length: > 0 } dossier && !cashRegister) html.Append(Item("Mã hồ sơ:", dossier));
        if (version is "2.1.0" or "2.1.1") html.Append(Item("Mã cửa hàng:", Text(d, "chma")) + Item("Tên cửa hàng:", Text(d, "chten")));
        html.Append(Item("Địa chỉ:", Text(d, "nbdchi")) + Item("Điện thoại:", Text(d, "nbsdthoai")) + Item("Số tài khoản:", $"{Text(d, "nbstkhoan")}   {Text(d, "nbtnhang")}".Trim()));
        if (Text(d, "mstdvnunlhdon") is { Length: > 0 } delegated)
            html.Append("<li><div class='vip-divide' style='margin:5px 0'></div></li>" + Item("Mã số thuế đơn vị nhận ủy nhiệm:", delegated) + Item("Tên đơn vị nhận ủy nhiệm:", Text(d, "tdvnunlhdon")) + Item("Địa chỉ đơn vị nhận ủy nhiệm:", Text(d, "dcdvnunlhdon")));
        html.Append("<li><div class='vip-divide' style='margin:5px 0'></div></li>");
        html.Append(Item("Tên người mua:", Text(d, "nmten")) + Item("Họ tên người mua hàng:", Text(d, "nmtnmua") is { Length: > 0 } buyer ? buyer : Text(d, "nmhvtnmhang")) + Item("Mã số thuế:", Text(d, "nmmst")));
        if (version is "2.1.0" or "2.1.1")
        {
            if (!cashRegister) html.Append(Item("Mã ĐVCQHVNSNN:", Text(d, "nmmdvqhnsach")) + Item("CCCD người mua:", Text(d, "nmcmnd")));
            html.Append(Item("Số hộ chiếu:", Text(d, "nmshchieu")));
        }
        html.Append(Item("Địa chỉ:", Text(d, "nmdchi")));
        if (version == "2.1.1") html.Append(Item("Tỉnh/Thành phố:", Text(d, "nmttinh") is { Length: > 0 } province ? province : Text(d, "nmmtinh")) + Item("Xã/Phường:", Text(d, "nmtxa") is { Length: > 0 } ward ? ward : Text(d, "nmmxa")) + Item("Email:", Text(d, "nmdctdtu")));
        html.Append(Item("Điện thoại:", Text(d, "nmsdthoai")));
        html.Append(cashRegister ? Item("Căn cước công dân:", Text(d, "nmcccd")) : Item("Số tài khoản:", $"{Text(d, "nmstkhoan")}   {Text(d, "nmtnhang")}".Trim()));
        html.Append(Item("Hình thức thanh toán:", Text(d, "thtttoan")));
        var currency = Text(d, "dvtte");
        if (Text(d, "hdntgia") != "1") html.Append(Pair(Field("Đơn vị tiền tệ:", currency), currency is "VND" or "" ? "" : Field("Tỷ giá:", Number(d, "tgia"))));
        html.Append(Pair(Field("Số bảng kê:", Text(d, "dksbke")), Field("Ngày bảng kê:", Date("dknlbke", "dd/MM/yyyy"))));
        html.Append("</ul><table class='res-tb'><thead><tr><th>STT</th><th>Tính chất</th><th>Loại hàng hoá đặc trưng</th><th>Tên hàng hóa, dịch vụ</th><th>Đơn vị tính</th><th>Số lượng</th><th>Đơn giá</th><th>Chiết khấu</th><th>Thuế suất</th><th>Thành tiền chưa có thuế GTGT</th></tr></thead><tbody>");
        var lines = Array(d, "hdhhdvu").OrderBy(l => decimal.TryParse(Text(l, "stt"), NumberStyles.Number, CultureInfo.InvariantCulture, out var n) ? n : decimal.MaxValue).ToList();
        for (var n = 0; n < lines.Count; n++)
        {
            var l = lines[n]; var rate = Text(l, "ltsuat");
            if (rate == "KHAC") rate = decimal.TryParse(Text(l, "tsuat"), NumberStyles.Number, CultureInfo.InvariantCulture, out var r) && r > 0 ? (r * 100).ToString("0.##", Vi) + "%" : "Khác";
            html.Append($"<tr><td class='tx-center'>{n + 1}</td><td>{H(LineKinds.GetValueOrDefault(Text(l, "tchat"), ""))}</td><td></td><td>{H(Text(l, "ten"))}</td><td>{H(Text(l, "dvtinh"))}</td><td class='tx-center'>{H(Number(l, "sluong"))}</td><td class='tx-center'>{H(Number(l, "dgia"))}</td><td class='tx-center'>{H(Number(l, "stckhau"))}</td><td class='tx-center'>{H(rate)}</td><td class='tx-center'>{H(Number(l, "thtien"))}</td></tr>");
        }
        html.Append("</tbody></table><div class='summary' style='display:flex;justify-content:space-between'><div style='margin-right:10px'>");
        var fees = Array(d, "thttlphi").ToList();
        if (fees.Count > 0 && !(symbol.Length > 3 && symbol[3] == 'M'))
        {
            html.Append("<table class='res-tb'><thead><tr><th>STT</th><th>Tên loại phí</th><th>Tiền phí</th></tr></thead><tbody>");
            for (var n = 0; n < fees.Count; n++) html.Append($"<tr><td class='tx-center'>{n + 1}</td><td class='tx-center'>{H(Text(fees[n], "tlphi"))}</td><td class='tx-center'>{H(Number(fees[n], "tphi"))}</td></tr>");
            html.Append("</tbody></table>");
        }
        html.Append("<table class='res-tb'><thead><tr><th>Thuế suất</th><th>Tổng tiền chưa thuế</th><th>Tổng tiền thuế</th></tr></thead><tbody>");
        foreach (var t in Array(d, "thttltsuat")) html.Append($"<tr><td class='tx-center'>{H(Text(t, "tsuat") == "KHAC" ? "Khác" : Text(t, "tsuat"))}</td><td class='tx-center'>{H(Number(t, "thtien"))}</td><td class='tx-center'>{H(Number(t, "tthue"))}</td></tr>");
        html.Append("</tbody></table></div><div><table class='res-tb'><tbody>");
        void Total(string label, string field) => html.Append($"<tr><td class='tx-center'>{label}</td><td class='tx-center'>{H(Number(d, field))}</td></tr>");
        Total("Tổng tiền chưa thuế<br>(Tổng cộng thành tiền chưa có thuế)", "tgtcthue");
        if (Text(d, "pban") == "2.0.1") Total("Tổng giảm trừ không chịu thuế", "tgtkcthue");
        Total("Tổng tiền thuế (Tổng cộng tiền thuế)", "tgtthue");
        Total("Tổng tiền phí", "tgtphi");
        Total("Tổng tiền chiết khấu thương mại", "ttcktmai");
        if (Text(d, "pban") == "2.0.1") Total("Tổng giảm trừ khác", "tgtkhac");
        Total("Tổng tiền thanh toán bằng số", "tgtttbso");
        html.Append($"<tr><td class='tx-center'>Tổng tiền thanh toán bằng chữ</td><td class='tx-center'>{H(Text(d, "tgtttbchu"))}</td></tr></tbody></table></div></div>");
        html.Append($"<div class='vip-divide'></div><div class='ft-sign'><div class='sign-dx'><h3><p>NGƯỜI MUA HÀNG</p><p><i>(Chữ ký số (nếu có))</i></p>{Signature("nmcks")}</h3><h3><p>NGƯỜI BÁN HÀNG</p><p><i>(Chữ ký điện tử, chữ ký số)</i></p>{Signature("nbcks")}</h3></div>");
        html.Append($"<div class='fd-end'><p><i>(Cần kiểm tra, đối chiếu khi lập, nhận hóa đơn)</i></p></div><div class='printed'>In chuyển đổi ngày {printedAt:dd/MM/yyyy HH:mm:ss} từ dữ liệu Cổng thông tin điện tử hóa đơn (hoadondientu.gdt.gov.vn)</div></div></div></body></html>");
        return html.ToString();
    }

    /// <summary>QR như qrcode.react của cổng: mức sửa lỗi L, không viền trắng.</summary>
    private static string? QrDataUri(string value)
    {
        if (value.Length == 0) return null;
        using var generator = new QRCodeGenerator();
        using var data = generator.CreateQrCode(value, QRCodeGenerator.ECCLevel.L);
        return "data:image/png;base64," + Convert.ToBase64String(new PngByteQRCode(data).GetGraphic(8, drawQuietZones: false));
    }

    public static string? FindEdge() => new[]
    {
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)
    }.Where(root => root.Length > 0).Select(root => Path.Combine(root, "Microsoft", "Edge", "Application", "msedge.exe")).FirstOrDefault(File.Exists);

    /// <summary>In HTML ra PDF bằng Edge headless (hồ sơ riêng trong workRoot). Không ghi đè PDF đã có.</summary>
    public static async Task PrintPdfAsync(string html, string pdfPath, string workRoot, CancellationToken ct)
    {
        var edge = FindEdge() ?? throw new InvalidDataException("Không tìm thấy Microsoft Edge để in PDF. Đã lưu bản HTML; mở và In → Lưu PDF.");
        Directory.CreateDirectory(workRoot); Directory.CreateDirectory(Path.GetDirectoryName(pdfPath)!);
        var id = Guid.NewGuid().ToString("N");
        var htmlPath = Path.Combine(workRoot, id + ".html"); var temp = pdfPath + "." + id + ".tmp";
        try
        {
            await File.WriteAllTextAsync(htmlPath, html, Encoding.UTF8, ct);
            var start = new ProcessStartInfo(edge) { UseShellExecute = false, CreateNoWindow = true };
            foreach (var argument in new[] { "--headless", "--disable-gpu", "--no-first-run", "--disable-extensions", "--no-pdf-header-footer", "--print-to-pdf-no-header",
                "--user-data-dir=" + Path.Combine(workRoot, "edge-profile"), "--print-to-pdf=" + temp, new Uri(htmlPath).AbsoluteUri }) start.ArgumentList.Add(argument);
            using var process = Process.Start(start) ?? throw new InvalidDataException("Không khởi động được Edge để in PDF.");
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct); timeout.CancelAfter(TimeSpan.FromSeconds(60));
            try { await process.WaitForExitAsync(timeout.Token); }
            catch (OperationCanceledException) { try { process.Kill(true); } catch (InvalidOperationException) { } if (ct.IsCancellationRequested) throw; throw new InvalidDataException("Edge in PDF quá 60 giây."); }
            var bytes = File.Exists(temp) ? await File.ReadAllBytesAsync(temp, ct) : [];
            if (bytes is not [(byte)'%', (byte)'P', (byte)'D', (byte)'F', ..]) throw new InvalidDataException("Edge không tạo được file PDF.");
            if (!File.Exists(pdfPath)) File.Move(temp, pdfPath);
        }
        finally { foreach (var path in new[] { htmlPath, temp }) if (File.Exists(path)) File.Delete(path); }
    }
}
