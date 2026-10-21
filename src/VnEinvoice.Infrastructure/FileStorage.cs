using System.Security.Cryptography;
using System.Text.Json;
using VnEinvoice.Application;

namespace VnEinvoice.Infrastructure;

public sealed class AppSettings
{
    public int PortalMinimumIntervalMs { get; set; } = 300;
    public int PortalConcurrency { get; set; } = 2;
    /// <summary>Nơi xuất PDF hàng loạt lần gần nhất; mỗi lần xuất tạo thư mục con theo tên công ty.</summary>
    public string ExportRoot { get; set; } = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
    /// <summary>Tên đăng nhập phần mềm lần gần nhất; chỉ để điền sẵn, không lưu mật khẩu.</summary>
    public string AppLoginUser { get; set; } = "";
    public string InvoiceRoot { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VnEinvoiceManager", "Invoices");
    public static string DataRoot => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VnEinvoiceManager");
    public static AppSettings Load()
    {
        var path = Path.Combine(DataRoot, "settings.json");
        return File.Exists(path) ? JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path)) ?? new() : new();
    }
    public void Save()
    {
        InvoiceRoot = Path.GetFullPath(InvoiceRoot);
        Directory.CreateDirectory(InvoiceRoot); Directory.CreateDirectory(DataRoot);
        var path = Path.Combine(DataRoot, "settings.json");
        File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(this));
        File.Move(path + ".tmp", path, true);
    }
}
public sealed class FileStorage(AppSettings settings) : IInvoiceStorage
{
    public async Task<string> StoreXmlAsync(byte[] bytes, StoredInvoice invoice, string taxCode, CancellationToken ct)
    {
        if (!AccountValidation.IsTaxCode(taxCode)) throw new InvalidDataException("MST không hợp lệ cho thư mục lưu trữ.");
        var d = invoice.Detail;
        var folder = Path.Combine(settings.InvoiceRoot, taxCode, d.IssueDate.ToString("yyyy"), d.IssueDate.ToString("MM"), invoice.Direction.ToString(), "XML");
        return await StoreImmutableAsync(bytes, folder, invoice.Hash + ".xml", ct);
    }
    public static async Task<string> StoreImmutableAsync(byte[] bytes, string folder, string name, CancellationToken ct)
    {
        if (Path.GetFileName(name) != name || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) throw new InvalidDataException("Tên file không hợp lệ.");
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, name);
        var hash = SHA256.HashData(bytes);
        if (File.Exists(path))
        {
            if (!SHA256.HashData(await File.ReadAllBytesAsync(path, ct)).SequenceEqual(hash)) throw new InvalidDataException("File lưu trữ đã bị thay đổi; không ghi đè.");
            return path;
        }
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await File.WriteAllBytesAsync(temporary, bytes, ct);
            if (!SHA256.HashData(await File.ReadAllBytesAsync(temporary, ct)).SequenceEqual(hash)) throw new IOException("Kiểm tra SHA-256 thất bại.");
            ct.ThrowIfCancellationRequested(); File.Move(temporary, path, false); return path;
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
}
