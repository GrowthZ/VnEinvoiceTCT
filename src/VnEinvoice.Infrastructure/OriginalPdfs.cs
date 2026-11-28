using System.Security.Cryptography;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;
using PdfSharp.Pdf.IO;
using VnEinvoice.Application;

namespace VnEinvoice.Infrastructure;

/// <summary>Đọc MSTTCGP và "thông tin khác" từ XML hóa đơn (TT78) hoặc JSON chi tiết của cổng HĐĐT.</summary>
public static class InvoiceLookupReader
{
    /// <summary>XML DLHDon: TTChung/MSTTCGP, NBan/MST; mọi phần tử TTin (TTruong, DLieu) ở bất kỳ khối TTKhac nào.</summary>
    public static InvoiceLookupData FromXml(byte[] xml)
    {
        using var stream = new MemoryStream(xml, false);
        using var reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 20 * 1024 * 1024 });
        var doc = XDocument.Load(reader);
        string First(string name) => doc.Descendants().FirstOrDefault(e => e.Name.LocalName == name)?.Value.Trim() ?? "";
        var seller = doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "NBan")?.Elements().FirstOrDefault(e => e.Name.LocalName == "MST")?.Value.Trim() ?? "";
        var fields = doc.Descendants().Where(e => e.Name.LocalName == "TTin").Select(e => new KeyValuePair<string, string>(
            e.Elements().FirstOrDefault(c => c.Name.LocalName == "TTruong")?.Value.Trim() ?? "", e.Elements().FirstOrDefault(c => c.Name.LocalName == "DLieu")?.Value.Trim() ?? ""));
        return new(First("MSTTCGP"), seller, fields.Where(f => f.Key.Length > 0));
    }

    /// <summary>JSON /invoices/detail: msttcgp, nbmst; mảng ttkhac/cttkhac/nbttkhac/nmttkhac/ttttkhac gồm { ttruong, dlieu }.</summary>
    public static InvoiceLookupData FromPortalJson(JsonElement detail)
    {
        string Text(JsonElement e, string name) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind is JsonValueKind.String or JsonValueKind.Number ? v.ToString().Trim() : "";
        var fields = new List<KeyValuePair<string, string>>();
        foreach (var name in new[] { "ttkhac", "cttkhac", "nbttkhac", "nmttkhac", "ttttkhac" })
            if (detail.TryGetProperty(name, out var array) && array.ValueKind == JsonValueKind.Array)
                foreach (var item in array.EnumerateArray()) if (Text(item, "ttruong") is { Length: > 0 } key) fields.Add(new(key, Text(item, "dlieu")));
        return new(Text(detail, "msttcgp"), Text(detail, "nbmst"), fields);
    }
}

/// <summary>
/// PDF gốc tải từ trang tra cứu của NCC: lưu cạnh bản in dựng lại của hóa đơn, tên thêm hậu tố _NCC, kèm .source.json ghi nguồn.
/// Kiểm tra là PDF đọc được; file đã lưu không bị ghi đè.
/// </summary>
public static class OriginalPdfStore
{
    public const int MaxBytes = 30 * 1024 * 1024;

    public static string PathFor(string root, string accountTaxCode, DateTime issueDate, string direction, string sellerTaxCode, string template, string symbol, string number) =>
        Path.Combine(root, accountTaxCode, issueDate.ToString("yyyy"), issueDate.ToString("MM"), direction, "PDF",
            string.Concat($"{sellerTaxCode}_{template}{symbol}_{number}".Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)) + "_NCC.pdf");

    /// <summary>Lưu PDF; đã có file cùng nội dung thì giữ nguyên, khác nội dung thì báo lỗi (không ghi đè).</summary>
    public static async Task<string> SaveAsync(string path, byte[] pdf, string source, CancellationToken ct)
    {
        Validate(pdf);
        var stored = await FileStorage.StoreImmutableAsync(pdf, Path.GetDirectoryName(path)!, Path.GetFileName(path), ct);
        var meta = Path.ChangeExtension(stored, ".source.json");
        if (!File.Exists(meta))
            await File.WriteAllTextAsync(meta, JsonSerializer.Serialize(new { Source = source, SavedAtUtc = DateTime.UtcNow, Sha256 = Convert.ToHexString(SHA256.HashData(pdf)) }), ct);
        return stored;
    }

    public static void Validate(byte[] pdf)
    {
        if (pdf.Length is < 64 or > MaxBytes || !pdf.AsSpan().StartsWith("%PDF-"u8)) throw new InvalidDataException("File không phải PDF hợp lệ (hoặc vượt 30 MB).");
        try { using var stream = new MemoryStream(pdf, false); using var doc = PdfReader.Open(stream, PdfDocumentOpenMode.Import); if (doc.PageCount == 0) throw new InvalidDataException("PDF không có trang nào."); }
        catch (Exception ex) when (ex is not InvalidDataException) { throw new InvalidDataException("PDF bị hỏng hoặc có mật khẩu; không lưu.", ex); }
    }
}
