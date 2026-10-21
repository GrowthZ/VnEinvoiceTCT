using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Xml;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;
using VnEinvoice.Application;

namespace VnEinvoice.Infrastructure;

public static class DocumentService
{
    public static string RenderHtml(StoredInvoice invoice)
    {
        var d = invoice.Detail;
        static string E(object? value) => WebUtility.HtmlEncode(Convert.ToString(value, CultureInfo.GetCultureInfo("vi-VN"))) ?? "";
        string Value(string field, decimal value) => invoice.MissingFields.Contains(field) ? "Chưa có dữ liệu" : E(value);
        var html = new StringBuilder("<!doctype html><html lang='vi'><meta charset='utf-8'><meta http-equiv='Content-Security-Policy' content=\"default-src 'none'; style-src 'unsafe-inline'\"><title>Hóa đơn offline</title><style>body{font:15px Segoe UI;margin:40px;color:#183044}table{border-collapse:collapse;width:100%}td,th{padding:10px;border:1px solid #ddd}aside{background:#fff3cf;padding:16px}</style><h1>Hóa đơn điện tử</h1><aside>Bản HTML do phần mềm tạo từ XML. Không phải PDF gốc nhà cung cấp; chưa xác minh chữ ký số.</aside>");
        html.Append($"<h2>{E(d.InvoiceSymbol)} / {E(d.InvoiceNumber)} • {E(d.IssueDate.ToString("dd/MM/yyyy"))}</h2><p>Bên bán: {E(d.SellerName)} — {E(d.SellerTaxCode)}<br>{E(d.SellerAddress)}</p><p>Bên mua: {E(d.BuyerName)} — {E(d.BuyerTaxCode)}<br>{E(d.BuyerAddress)}</p><p>{E(invoice.ReviewReason)}</p><p>Hóa đơn liên quan: {E(d.RelatedInvoiceKey)}</p><table><tr><th>Hàng hóa</th><th>ĐVT</th><th>SL</th><th>Đơn giá</th><th>Tiền hàng</th><th>Thuế suất</th><th>Thuế</th></tr>");
        for (var index = 0; index < d.Items.Count; index++)
        {
            var i = d.Items[index];
            html.Append($"<tr><td>{E(i.ProductName)}</td><td>{E(i.Unit)}</td><td>{Value($"Items.{index}.SLuong", i.Quantity)}</td><td>{Value($"Items.{index}.DGia", i.UnitPrice)}</td><td>{Value($"Items.{index}.ThTien", i.TotalAmount)}</td><td>{E(i.TaxRate)}</td><td>{Value($"Items.{index}.TThue", i.TaxAmount)}</td></tr>");
        }
        html.Append($"</table><h3>Tiền hàng: {Value("TgTCThue", d.SubTotal)} • Thuế: {Value("TgTThue", d.TaxAmount)} • Thanh toán: {Value("TgTTTBSo", d.GrandTotal)}</h3><p>XML gốc: {E(d.SourceXmlPath)}</p></html>"); return html.ToString();
    }
    public static async Task<string> SaveHtmlAsync(StoredInvoice invoice, CancellationToken ct)
    {
        var directory = Path.GetDirectoryName(invoice.Detail.SourceXmlPath) ?? throw new InvalidDataException("Không tìm thấy đường dẫn XML.");
        return await FileStorage.StoreImmutableAsync(Encoding.UTF8.GetBytes(RenderHtml(invoice)), Path.Combine(directory, "..", "HTML"), invoice.Hash + "-" + Guid.NewGuid().ToString("N") + ".html", ct);
    }
    public static async Task<string> ImportFilingAsync(string path, string root, Guid accountId, CancellationToken ct)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext is not (".xml" or ".pdf")) throw new InvalidDataException("Chỉ chấp nhận XML hoặc PDF.");
        if (new FileInfo(path).Length > 50 * 1024 * 1024) throw new InvalidDataException("Tờ khai vượt 50 MB.");
        var bytes = await File.ReadAllBytesAsync(path, ct);
        if (ext == ".xml")
        {
            using var stream = new MemoryStream(bytes); using var reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 50 * 1024 * 1024 }); while (reader.Read()) ct.ThrowIfCancellationRequested();
        }
        else { using var stream = new MemoryStream(bytes); using var pdf = PdfReader.Open(stream, PdfDocumentOpenMode.Import); }
        return await FileStorage.StoreImmutableAsync(bytes, Path.Combine(root, "TaxFilings", accountId.ToString("N")), Convert.ToHexString(SHA256.HashData(bytes)) + ext, ct);
    }
    public static Task MergePdfAsync(IReadOnlyList<string> paths, string output, CancellationToken ct) => Task.Run(() =>
    {
        var temp = output + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using var result = new PdfDocument();
            foreach (var path in paths)
            {
                ct.ThrowIfCancellationRequested(); using var input = PdfReader.Open(path, PdfDocumentOpenMode.Import);
                foreach (var page in input.Pages) { ct.ThrowIfCancellationRequested(); result.AddPage(page); }
            }
            if (result.PageCount == 0) throw new InvalidDataException("Chưa có trang PDF để ghép.");
            result.Save(temp); ct.ThrowIfCancellationRequested(); File.Move(temp, output, true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }, ct);
}
