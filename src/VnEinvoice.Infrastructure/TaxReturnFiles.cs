using System.Xml;
using VnEinvoice.Application;

namespace VnEinvoice.Infrastructure;

/// <summary>
/// Lưu tệp tờ khai/phụ lục/thông báo tải từ Thuế điện tử: {gốc}/{MST}/ToKhai/{năm nộp}/{mã giao dịch}/.
/// Tên tệp do phần mềm đặt từ mã số của cổng (chỉ chữ số), không dùng tên cổng gửi về. File đã lưu không bị ghi đè.
/// </summary>
public static class TaxReturnFiles
{
    public static string Folder(string root, string taxCode, FilingRecord filing)
    {
        if (!AccountValidation.IsTaxCode(taxCode)) throw new InvalidDataException("MST không hợp lệ cho thư mục lưu trữ.");
        if (!EtaxHtml.IsId(filing.TransactionId)) throw new InvalidDataException("Mã giao dịch tờ khai không hợp lệ.");
        var year = (filing.SubmittedAt ?? DateTime.Today).Year.ToString("0000");
        return Path.Combine(root, taxCode, "ToKhai", year, filing.TransactionId);
    }

    /// <summary>Kiểm tra XML thuộc đúng doanh nghiệp rồi lưu bất biến. prefix: ToKhai, PhuLuc, ThongBao.</summary>
    public static Task<string> StoreAsync(string folder, string prefix, string id, PortalFile file, string taxCode, CancellationToken ct)
    {
        if (!EtaxHtml.IsId(id)) throw new InvalidDataException("Mã tệp không hợp lệ.");
        if (file.Extension == ".xml") EnsureTaxCode(file.Content, taxCode);
        return FileStorage.StoreImmutableAsync(file.Content, folder, $"{prefix}_{id}{file.Extension}", ct);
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
