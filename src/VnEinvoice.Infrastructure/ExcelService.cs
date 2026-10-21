using System.Data;
using System.Globalization;
using System.IO.Compression;
using MiniExcelLibs;
using MiniExcelLibs.Attributes;
using MiniExcelLibs.OpenXml;
using VnEinvoice.Application;
using VnEinvoice.Core.Models;

namespace VnEinvoice.Infrastructure;

public sealed class ExcelService(IWorkspaceStore store)
{
    public async Task<List<AccountImportRow>> PreviewAccountsAsync(string path, CancellationToken ct)
    {
        var existing = (await store.AccountsAsync(ct)).Select(a => a.TaxCode).ToHashSet();
        return await Task.Run(() =>
        {
            var rows = new List<AccountImportRow>(); var seen = new HashSet<string>(); var number = 1;
            foreach (IDictionary<string, object> r in MiniExcel.Query(path, useHeaderRow: true))
            {
                ct.ThrowIfCancellationRequested(); number++;
                string Get(string key) => r.TryGetValue(key, out var value) ? Convert.ToString(value)?.Trim() ?? "" : "";
                var code = Get("MST"); var name = Get("TenDoanhNghiep");
                var error = !AccountValidation.IsTaxCode(code) ? "MST không hợp lệ (cột phải dạng Text)." : name.Length == 0 ? "Thiếu tên doanh nghiệp." : !seen.Add(code) ? "MST lặp trong file." : "";
                rows.Add(new(number, code, name, Get("DiaChi"), error, existing.Contains(code)));
            }
            return rows;
        }, ct);
    }
    public async Task<int> ImportAccountsAsync(IEnumerable<AccountImportRow> rows, bool updateDuplicates, CancellationToken ct)
    {
        var current = (await store.AccountsAsync(ct)).ToDictionary(a => a.TaxCode);
        var accounts = new List<AccountProfile>();
        foreach (var r in rows.Where(r => r.Error.Length == 0))
        {
            if (current.TryGetValue(r.TaxCode, out var a)) { if (!updateDuplicates) continue; }
            else a = new AccountProfile { TaxCode = r.TaxCode };
            a.BusinessName = r.Name; a.RegisteredAddress = r.Address; accounts.Add(a);
        }
        await store.SaveAccountsAsync(accounts, ct); return accounts.Count;
    }
    public static Task ExportAccountsAsync(string path, IEnumerable<AccountProfile> accounts, CancellationToken ct) => WriteAsync(path,
        accounts.Select(a => new { MST = a.TaxCode, TenDoanhNghiep = a.BusinessName, DiaChi = a.RegisteredAddress }).ToArray(), ct);
    public static Task TemplateAsync(string path, CancellationToken ct) => WriteAsync(path, Table("DoanhNghiep", ("MST", typeof(string)), ("TenDoanhNghiep", typeof(string)), ("DiaChi", typeof(string))), ct);

    public static async Task ExportInvoicesAsync(string path, IReadOnlyList<StoredInvoice> invoices, IProgress<JobProgress>? progress, CancellationToken ct)
    {
        var summary = Table("TongHop", ("SoHoaDon", typeof(string)), ("KyHieu", typeof(string)), ("Ngay", typeof(DateTime)), ("MSTBan", typeof(string)), ("MSTMua", typeof(string)), ("TienHang", typeof(decimal)), ("Thue", typeof(decimal)), ("ThanhToan", typeof(decimal)), ("DuocCongTongDaXacMinh", typeof(bool)), ("CanKiemTra", typeof(string)));
        summary.Columns.Add("HoaDonLienQuan", typeof(string));
        var detail = Table("ChiTietHangHoa", ("SoHoaDon", typeof(string)), ("KyHieu", typeof(string)), ("MSTBan", typeof(string)), ("Dong", typeof(int)), ("HangHoa", typeof(string)), ("MaHang", typeof(string)), ("DonVi", typeof(string)), ("SoLuong", typeof(decimal)), ("DonGia", typeof(decimal)), ("TienHang", typeof(decimal)), ("ThueSuatGoc", typeof(string)), ("Thue", typeof(decimal)));
        var sheets = new Dictionary<string, object> { [summary.TableName] = summary, [detail.TableName] = detail };
        foreach (var name in new[] { "Thue0", "Thue5", "Thue8", "Thue10", "KhongChiuThue", "KhongKeKhai" }) sheets[name] = detail.Clone();
        var relations = summary.Clone(); var review = summary.Clone(); sheets["DieuChinhThayThe"] = relations; sheets["CanKiemTra"] = review;
        for (var n = 0; n < invoices.Count; n++)
        {
            ct.ThrowIfCancellationRequested(); var invoice = invoices[n]; var d = invoice.Detail;
            object Value(string field, decimal value) => invoice.MissingFields.Contains(field) ? DBNull.Value : value;
            var row = summary.Rows.Add(d.InvoiceNumber, d.InvoiceSymbol, d.IssueDate, d.SellerTaxCode, d.BuyerTaxCode, Value("TgTCThue", d.SubTotal), Value("TgTThue", d.TaxAmount), Value("TgTTTBSo", d.GrandTotal), invoice.IncludedInTotals, invoice.ReviewReason, d.RelatedInvoiceKey);
            if (!invoice.IncludedInTotals) review.ImportRow(row);
            if (!string.IsNullOrEmpty(d.RelatedInvoiceKey) || d.Status is InvoiceLifecycleStatus.Adjusted or InvoiceLifecycleStatus.Replaced) relations.ImportRow(row);
            for (var index = 0; index < d.Items.Count; index++)
            {
                var item = d.Items[index];
                var line = detail.Rows.Add(d.InvoiceNumber, d.InvoiceSymbol, d.SellerTaxCode, item.LineNumber, item.ProductName, item.ProductCode, item.Unit, Value($"Items.{index}.SLuong", item.Quantity), Value($"Items.{index}.DGia", item.UnitPrice), Value($"Items.{index}.ThTien", item.TotalAmount), item.TaxRate, Value($"Items.{index}.TThue", item.TaxAmount));
                var bucket = item.TaxRate.Trim().ToUpperInvariant() switch { "0%" or "0" => "Thue0", "5%" or "5" => "Thue5", "8%" or "8" => "Thue8", "10%" or "10" => "Thue10", "KCT" => "KhongChiuThue", "KKKNT" => "KhongKeKhai", _ => null };
                if (bucket != null) ((DataTable)sheets[bucket]).ImportRow(line);
            }
            progress?.Report(new("Chuẩn bị báo cáo", n + 1, invoices.Count));
        }
        await WriteAsync(path, sheets, ct);
    }
    /// <summary>
    /// Mẫu "So sánh HĐ điều chỉnh" của khách hàng (Templates/SoSanhHoaDonDieuChinh.xlsx): mỗi HĐ thay thế/điều chỉnh một dòng cạnh HĐ gốc.
    /// Original = HĐ gốc trong danh sách đã tải; null (khác kỳ tìm kiếm) thì chỉ có ký hiệu/số/ngày từ hóa đơn mới, tiền và chênh lệch để trống.
    /// </summary>
    public static async Task ExportAdjustmentsAsync(string path, IReadOnlyList<(InvoiceMetadata Changed, InvoiceMetadata? Original)> pairs, DateTime exportedAt, CancellationToken ct)
    {
        static string Partner(InvoiceMetadata i) => i.Direction == InvoiceDirection.Incoming ? i.SellerName : i.BuyerName;
        static object Number(string text) => long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var value) ? value : text;
        static object Day(DateTime date) => date == default ? "" : date.ToOADate(); // template ghi DateTime thành chữ; số OADate + định dạng ô mới là ngày
        static string Kind(InvoiceMetadata i) => i.Original!.StatusText == GdtInvoicePortalAdapter.StatusLabels[4] ? "thay thế" : "điều chỉnh";
        var rows = pairs.Select((pair, n) =>
        {
            var (changed, loaded) = pair; var original = loaded ?? changed.Original!;
            object Diff(Func<InvoiceMetadata, decimal> amount) => loaded == null ? "" : amount(changed) - amount(loaded);
            var days = original.IssueDate == default ? (int?)null : (changed.IssueDate - original.IssueDate).Days;
            var notes = new List<string>();
            if (loaded == null) notes.Add("HĐ gốc không có trong danh sách đã tải (khác kỳ tìm kiếm)");
            else if ((changed.SubTotal, changed.TaxAmount, changed.TotalAmount) != (loaded.SubTotal, loaded.TaxAmount, loaded.TotalAmount)) notes.Add("Có chênh lệch số tiền");
            if (days is not (null or 0)) notes.Add($"Lệch {days} ngày");
            return new Dictionary<string, object>
            {
                ["Stt"] = n + 1, ["KyHieu"] = changed.InvoiceSymbol, ["SoHd"] = Number(changed.InvoiceNumber), ["Ngay"] = Day(changed.IssueDate), ["Ten"] = Partner(changed),
                ["TienHang"] = changed.SubTotal, ["TienThue"] = changed.TaxAmount, ["TongTT"] = changed.TotalAmount,
                ["GocKyHieu"] = original.InvoiceSymbol, ["GocSoHd"] = Number(original.InvoiceNumber), ["GocNgay"] = Day(original.IssueDate), ["GocTen"] = Partner(original),
                ["GocTienHang"] = loaded?.SubTotal ?? (object)"", ["GocTienThue"] = loaded?.TaxAmount ?? (object)"", ["GocTongTT"] = loaded?.TotalAmount ?? (object)"",
                ["Thang"] = changed.IssueDate.Month, ["Quy"] = (changed.IssueDate.Month + 2) / 3, ["Nam"] = changed.IssueDate.Year, ["LechNgay"] = days ?? (object)"",
                ["LechTienHang"] = Diff(i => i.SubTotal), ["LechTienThue"] = Diff(i => i.TaxAmount), ["LechTongTT"] = Diff(i => i.TotalAmount),
                ["LyDo"] = changed.OriginalNote, ["GhiChu"] = string.Join("; ", notes)
            };
        }).ToList();
        var kinds = pairs.Select(p => Kind(p.Changed)).Distinct().ToList();
        var kind = kinds.Count == 1 ? kinds[0] : "điều chỉnh / thay thế"; var title = kind.ToUpperInvariant();
        await using var template = typeof(ExcelService).Assembly.GetManifestResourceStream("SoSanhHoaDonDieuChinh.xlsx")!;
        using var bytes = new MemoryStream(); await template.CopyToAsync(bytes, ct);
        await WriteAsync(path, new Dictionary<string, object>
        {
            ["TieuDe"] = $"BÁO CÁO SO SÁNH HÓA ĐƠN ĐÃ BỊ {title} VỚI HÓA ĐƠN {title}", ["NgayXuat"] = $"Ngày xuất báo cáo: {exportedAt:dd/MM/yyyy HH:mm:ss}",
            ["TongSo"] = $"Tổng số HĐ đã bị {kind}: {pairs.Select(p => p.Changed.Original!.Id).Distinct().Count()} | Tổng số HĐ {kind}: {pairs.Count}",
            ["NhomMoi"] = $"THÔNG TIN HÓA ĐƠN {title}", ["NhomGoc"] = $"THÔNG TIN HÓA ĐƠN GỐC (ĐÃ BỊ {title})", ["rows"] = rows
        }, ct, bytes.ToArray());
    }
    /// <summary>
    /// Cột ngày luôn hiện dd/MM/yyyy mà vẫn là ô kiểu ngày (sắp xếp/lọc được). Mặc định MiniExcel dùng "ngày ngắn" (numFmt 14)
    /// nên Excel hiện theo vùng của máy, vd 7/1/2026 trên Windows en-US. Cột không có trong dữ liệu thì bị bỏ qua.
    /// </summary>
    private static readonly OpenXmlConfiguration DateColumns = new() { DynamicColumns = [new DynamicExcelColumn("Ngay") { Format = "dd/MM/yyyy" }, new DynamicExcelColumn("NgayLap") { Format = "dd/MM/yyyy" }] };
    /// <param name="template">File mẫu .xlsx: data điền vào các ô {{...}} (MiniExcel template), giữ nguyên gộp ô/định dạng của mẫu.</param>
    /// File đích đã có thì chỉ bị thay sau khi file mới ghi và kiểm tra xong (hộp thoại Lưu đã hỏi người dùng có ghi đè không).
    public static async Task WriteAsync(string path, object data, CancellationToken ct, byte[]? template = null)
    {
        var temp = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!, Guid.NewGuid().ToString("N") + ".xlsx");
        try
        {
            await Task.Run(() =>
            {
                // shortcut: cancellation waits for the workbook writer; use streaming cancellation for large-report workloads.
                ct.ThrowIfCancellationRequested();
                if (template == null) MiniExcel.SaveAs(temp, data, configuration: DateColumns); else MiniExcel.SaveAsByTemplate(temp, template, data);
                ct.ThrowIfCancellationRequested();
                using var archive = ZipFile.OpenRead(temp);
                if (archive.GetEntry("xl/workbook.xml") is null || !archive.Entries.Any(e => e.FullName.StartsWith("xl/worksheets/", StringComparison.Ordinal)))
                    throw new InvalidDataException("File Excel tạo ra không có cấu trúc workbook hợp lệ.");
            }, ct);
            File.Move(temp, path, true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
    private static DataTable Table(string name, params (string Name, Type Type)[] columns)
    {
        var table = new DataTable(name); foreach (var (column, type) in columns) table.Columns.Add(column, type); return table;
    }
}
