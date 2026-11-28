using System.IO.Compression;
using System.Xml;
using VnEinvoice.Application;

namespace VnEinvoice.Infrastructure;

/// <summary>
/// Lưu tệp hồ sơ/tờ khai/thông báo tải từ cổng: {gốc}/{MST}/ToKhai/{năm nộp}/{mã hồ sơ}/.
/// Tên tệp do phần mềm đặt từ mã của cổng, không dùng tên cổng gửi về. File đã lưu không bị ghi đè.
/// </summary>
public static class TaxReturnFiles
{
    private const int MaxEntries = 50;
    private const long MaxExtractedBytes = 100L * 1024 * 1024;
    private static readonly HashSet<string> AllowedExtensions = [".xml", ".pdf", ".xls", ".xlsx", ".doc", ".docx", ".jpg", ".png", ".txt"];

    public static string Folder(string root, string taxCode, FilingRecord filing)
    {
        if (!AccountValidation.IsTaxCode(taxCode)) throw new InvalidDataException("MST không hợp lệ cho thư mục lưu trữ.");
        if (!DvcHtml.IsDossierId(filing.TransactionId)) throw new InvalidDataException("Mã hồ sơ không hợp lệ.");
        var year = (filing.SubmittedAt ?? DateTime.Today).Year.ToString("0000");
        return Path.Combine(root, taxCode, "ToKhai", year, filing.TransactionId);
    }

    /// <summary>Kiểm tra XML thuộc đúng doanh nghiệp rồi lưu bất biến. prefix: ToKhai, ThongBao.</summary>
    public static Task<string> StoreAsync(string folder, string prefix, string id, PortalFile file, string taxCode, CancellationToken ct)
    {
        if (!DvcHtml.IsDossierId(id)) throw new InvalidDataException("Mã tệp không hợp lệ.");
        if (file.Extension == ".xml") EnsureTaxCode(file.Content, taxCode);
        return FileStorage.StoreImmutableAsync(file.Content, folder, $"{prefix}_{id}{file.Extension}", ct);
    }

    /// <summary>
    /// Hồ sơ tải từ dịch vụ công là zip (files_{mã hồ sơ}_0.xml, …). Giải nén từng tệp thành ToKhai_{mã hồ sơ}[_n].{đuôi},
    /// kiểm tra MST trong mọi XML trước khi ghi. Trả về đường dẫn tờ khai XML đầu tiên (hoặc tệp đầu tiên nếu không có XML).
    /// </summary>
    public static async Task<string> StoreDossierAsync(string folder, string dossierId, PortalFile file, string taxCode, CancellationToken ct)
    {
        if (file.Extension != ".zip") return await StoreAsync(folder, "ToKhai", dossierId, file, taxCode, ct);
        var entries = new List<(string Extension, byte[] Content)>();
        var valid = true; var tooLarge = false;
        try
        {
            using var zip = new ZipArchive(new MemoryStream(file.Content), ZipArchiveMode.Read);
            long total = 0;
            foreach (var entry in zip.Entries.Where(e => e.Name.Length > 0).OrderBy(e => e.FullName, StringComparer.Ordinal))
            {
                if (entries.Count >= MaxEntries || entry.Length > MaxExtractedBytes || (total += entry.Length) > MaxExtractedBytes) { tooLarge = true; break; }
                var extension = Path.GetExtension(entry.Name).ToLowerInvariant();
                // Đọc tối đa đúng kích thước khai báo + 1 byte: tệp giải nén dài hơn khai báo thì từ chối (chống zip bomb).
                var content = new byte[entry.Length + 1]; var read = 0;
                await using (var stream = entry.Open())
                    for (int n; read < content.Length && (n = await stream.ReadAsync(content.AsMemory(read), ct)) > 0;) read += n;
                if (read != entry.Length) { valid = false; break; }
                entries.Add((AllowedExtensions.Contains(extension) ? extension : ".bin", content[..read]));
            }
        }
        // ZipArchive báo zip hỏng bằng InvalidDataException/IOException với thông điệp tiếng Anh.
        catch (Exception ex) when (ex is InvalidDataException or IOException or NotSupportedException) { valid = false; }
        if (tooLarge) throw new InvalidDataException("Hồ sơ nén vượt giới hạn cho phép. Không lưu tệp.");
        if (!valid) throw new InvalidDataException("Hồ sơ tải từ cổng không phải tệp nén hợp lệ. Không lưu tệp.");
        if (entries.Count == 0) throw new InvalidDataException("Hồ sơ tải từ cổng không có tệp nào.");
        foreach (var (extension, content) in entries) if (extension == ".xml") EnsureTaxCode(content, taxCode);
        var paths = new List<string>();
        for (var i = 0; i < entries.Count; i++)
        {
            var name = entries.Count == 1 ? $"ToKhai_{dossierId}{entries[i].Extension}" : $"ToKhai_{dossierId}_{i + 1}{entries[i].Extension}";
            paths.Add(await FileStorage.StoreImmutableAsync(entries[i].Content, folder, name, ct));
        }
        return paths.FirstOrDefault(p => p.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)) ?? paths[0];
    }

    /// <summary>
    /// Tờ khai ghi MST người nộp ở NNT/mst, thông báo ghi ở NNhanTBaoThue/maNNhan. Có MST khác doanh nghiệp đang chọn thì từ chối,
    /// tránh lưu nhầm hồ sơ của doanh nghiệp khác. XML không đọc được cũng từ chối.
    /// </summary>
    public static void EnsureTaxCode(byte[] xml, string taxCode)
    {
        try
        {
            using var stream = new MemoryStream(xml);
            using var reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 60 * 1024 * 1024 });
            while (reader.Read())
            {
                if (reader.NodeType != XmlNodeType.Element || reader.LocalName is not ("mst" or "maNNhan")) continue;
                var value = reader.ReadElementContentAsString().Trim();
                if (value.Length == 0) continue;
                if (!string.Equals(value, taxCode, StringComparison.Ordinal))
                    throw new InvalidDataException($"Tệp tải về thuộc MST {value}, không khớp doanh nghiệp đang chọn ({taxCode}). Không lưu tệp.");
                return;
            }
        }
        catch (XmlException) { throw new InvalidDataException("Tệp XML tải từ cổng không hợp lệ. Không lưu tệp."); }
    }
}
