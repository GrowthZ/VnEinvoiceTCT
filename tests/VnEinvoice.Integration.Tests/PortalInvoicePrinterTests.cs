using System.IO;
using System.Text.Json;
using VnEinvoice.Infrastructure;
using Xunit;

namespace VnEinvoice.Integration.Tests;

[Trait("Category", "Integration")]
public sealed class PortalInvoicePrinterTests
{
    private const string Detail = """
        {"khmshdon":1,"lhdon":1,"khhdon":"C26TAA","shdon":123,"tchat":3,"pban":"2.1.0","qrcode":"SYNTHETIC|0100000009|C26TAA|123","khmshdgoc":1,"khhdgoc":"C26TAA","shdgoc":99,"tdlap":"2026-06-30T17:00:00Z","mhdon":"M1-26-ABC",
         "nbten":"<script>alert(1)</script>","nbmst":"0100000009","nmten":"Synthetic buyer","nmmst":"0100000001","dvtte":"VND",
         "hdhhdvu":[{"stt":2,"tchat":1,"ten":"Line two","sluong":120.5,"dgia":19963.18,"ltsuat":"8%","thtien":2405563},{"stt":1,"tchat":3,"ten":"Line one","ltsuat":"KHAC","tsuat":0.035,"thtien":-1000}],
         "thttltsuat":[{"tsuat":"8%","thtien":2405563,"tthue":192445}],"tgtttbso":2808008,"tgtttbchu":"Synthetic words",
         "nbcks":"{\"Subject\":\"O=Org, CN=Synthetic Seller, C=VN\",\"SigningTime\":\"2026-07-01T08:15:30\"}"}
        """;

    [Fact]
    public void RenderHtml_FollowsPortalPrintLayout_AndEscapesPortalText()
    {
        using var detail = JsonDocument.Parse(Detail);

        var html = PortalInvoicePrinter.RenderHtml(detail.RootElement, null, null, new DateTime(2026, 10, 10));
        var text = System.Net.WebUtility.HtmlDecode(html); // HtmlEncode viết Ó thành &#211;, trình duyệt vẫn hiển thị đúng

        Assert.Contains("HOÁ ĐƠN GIÁ TRỊ GIA TĂNG", text); // đúng chính tả tiêu đề trên cổng
        Assert.Contains("<img class='qr' alt='' src='data:image/png;base64,", html);
        Assert.Contains("Mã cửa hàng:", text); // pban 2.1.x
        Assert.Contains("Số bảng kê:", text); // cổng luôn hiện, kể cả khi trống
        Assert.Contains("Ký hiệu: 1C26TAA", text);
        Assert.Contains("Ngày 01 tháng 07 năm 2026", text); // 30/06 17:00 UTC = 01/07 giờ Việt Nam
        Assert.Contains("Điều chỉnh cho ký hiệu mẫu số hóa đơn <b>1</b>", text);
        Assert.Contains("19.963,18", text); // formatCurrencyNumber của cổng
        Assert.Contains("3,5%", text); // ltsuat KHAC → tsuat × 100
        Assert.True(text.IndexOf("Line one", StringComparison.Ordinal) < text.IndexOf("Line two", StringComparison.Ordinal)); // sắp theo stt
        Assert.Contains("Ký bởi Synthetic Seller", text);
        Assert.DoesNotContain("<script>", html);
        Assert.Contains("default-src 'none'", html);
    }

    [Fact]
    public async Task PrintPdfAsync_WithEdge_WritesPdfWithoutOverwriting()
    {
        if (PortalInvoicePrinter.FindEdge() == null) return; // máy không có Edge: luồng dự phòng HTML
        var root = Path.Combine(Path.GetTempPath(), "VnEinvoicePrintTests", Guid.NewGuid().ToString("N"));
        try
        {
            using var detail = JsonDocument.Parse(Detail);
            var pdf = Path.Combine(root, "PDF", "1C26TAA_123.pdf");

            await PortalInvoicePrinter.PrintPdfAsync(PortalInvoicePrinter.RenderHtml(detail.RootElement, null, null, DateTime.Now), pdf, Path.Combine(root, "work"), default);

            Assert.Equal("%PDF"u8.ToArray(), File.ReadAllBytes(pdf)[..4]);
            Assert.Single(Directory.GetFiles(Path.GetDirectoryName(pdf)!)); // không để lại file tạm
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }
}
