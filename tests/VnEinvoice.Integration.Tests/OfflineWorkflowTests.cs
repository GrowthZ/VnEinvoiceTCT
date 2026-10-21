using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using MiniExcelLibs;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;
using VnEinvoice.Application;
using VnEinvoice.Core.Models;
using VnEinvoice.Core.Security;
using VnEinvoice.Infrastructure;
using Xunit;

namespace VnEinvoice.Integration.Tests;

[Trait("Category", "Integration")]
public sealed class OfflineWorkflowTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "VnEinvoiceTests", Guid.NewGuid().ToString("N"));
    private readonly AccountProfile buyer = new() { TaxCode = "0100000002", BusinessName = "DOANH NGHIỆP KIỂM THỬ B" };
    private readonly XmlInvoiceParserService parser = new();
    private string Fixture => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "invoice.xml"));
    private StoredInvoice Parse(string? xml = null) => parser.Parse(Encoding.UTF8.GetBytes(xml ?? Fixture), buyer);
    private async Task<WorkspaceDatabase> Database()
    {
        var db = new WorkspaceDatabase(root); await db.InitializeAsync(); await db.SaveAccountsAsync([buyer]); return db;
    }
    [Fact] public void NamespacesDecimalsAndLeadingZerosArePreserved()
    {
        var old = CultureInfo.CurrentCulture; CultureInfo.CurrentCulture = new("vi-VN");
        try
        {
            var invoice = Parse(); Assert.Equal("000001", invoice.Detail.InvoiceNumber); Assert.Equal(326.54m, invoice.Detail.GrandTotal);
            Assert.Equal(2, invoice.Detail.Items.Count); Assert.Equal(new[] { "8%", "10%" }, invoice.Detail.Items.Select(i => i.TaxRate));
            Assert.Equal(InvoiceDirection.Incoming, invoice.Direction); Assert.False(invoice.IncludedInTotals); Assert.Equal(64, invoice.Hash.Length);
        }
        finally { CultureInfo.CurrentCulture = old; }
    }
    [Fact] public void WithoutNamespaceAndOutgoingAreSupported()
    {
        var seller = new AccountProfile { TaxCode = "0100000001", BusinessName = "Test" };
        var invoice = parser.Parse(Encoding.UTF8.GetBytes(Fixture.Replace(" xmlns=\"urn:vneinvoice:synthetic-test\"", "")), seller);
        Assert.Equal(InvoiceDirection.Outgoing, invoice.Direction);
    }
    [Fact] public async Task HouseholdIdentityCodeInXmlMatchesAfterSaveAndUpgrade()
    {
        // HKD (TT86): XML ghi số định danh 12 số thay cho MST 10 số.
        var hkd = new AccountProfile { TaxCode = "8000000001", BusinessName = "HKD KIỂM THỬ", IdentityCode = "001234567890" };
        var xml = Encoding.UTF8.GetBytes(Fixture.Replace("<MST>0100000001</MST>", "<MST>001234567890</MST>"));
        Assert.Throws<InvalidDataException>(() => parser.Parse(xml, new AccountProfile { TaxCode = hkd.TaxCode }));
        var db = new WorkspaceDatabase(root); await db.InitializeAsync(); await db.SaveAccountsAsync([hkd]);
        Assert.Equal(InvoiceDirection.Outgoing, parser.Parse(xml, (await db.AccountsAsync()).Single()).Direction);
        // Database v2 của bản cũ được nâng lên v3 mà không mất doanh nghiệp.
        using (var raw = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={db.DatabasePath};Pooling=False")) { raw.Open(); Dapper.SqlMapper.Execute(raw, "ALTER TABLE Accounts DROP COLUMN IdentityCode; PRAGMA user_version=2;"); }
        await db.InitializeAsync();
        Assert.Equal(("8000000001", ""), (await db.AccountsAsync()).Select(a => (a.TaxCode, a.IdentityCode)).Single());
    }
    [Theory]
    [InlineData("<PBan>2.0.1</PBan>", "<PBan>99.0</PBan>")]
    [InlineData("<SHDon>000001</SHDon>", "")]
    [InlineData("<NLap>2026-10-01</NLap>", "<NLap>bad</NLap>")]
    [InlineData("<TgTTTBSo>326.54</TgTTTBSo>", "<TgTTTBSo>326,54</TgTTTBSo>")]
    public void InvalidOrUnsupportedFieldsAreRejected(string before, string after) => Assert.Throws<InvalidDataException>(() => Parse(Fixture.Replace(before, after)));
    [Fact] public void MissingTotalsAreFlaggedInsteadOfInferred()
    {
        var invoice = Parse(Fixture.Replace("<TgTTTBSo>326.54</TgTTTBSo>", ""));
        Assert.Contains("Thiếu TgTTTBSo", invoice.ReviewReason); Assert.False(invoice.IncludedInTotals);
        Assert.Contains("TgTTTBSo", invoice.MissingFields);
        Assert.Null(new VnEinvoice.Desktop.InvoiceRow(invoice).GrandTotal);
        Assert.Contains("Chưa có dữ liệu", DocumentService.RenderHtml(invoice));
    }
    [Fact] public void ForeignCurrencyCannotBeMixedWithVnd() => Assert.Throws<InvalidDataException>(() => Parse(Fixture.Replace("<DVTTe>VND</DVTTe>", "<DVTTe>USD</DVTTe>")));
    [Fact] public void XxeAndMalformedXmlAreRejected()
    {
        Assert.Throws<XmlException>(() => Parse("<!DOCTYPE HDon [<!ENTITY secret SYSTEM 'file:///C:/secret.txt'>]><HDon>&secret;</HDon>"));
        Assert.Throws<XmlException>(() => Parse("<HDon>"));
    }
    [Fact] public void WrongCompanyIsRejected() => Assert.Throws<InvalidDataException>(() => parser.Parse(Encoding.UTF8.GetBytes(Fixture), new() { TaxCode = "0100000003" }));
    [Theory] [InlineData("1", InvoiceLifecycleStatus.Replaced)] [InlineData("2", InvoiceLifecycleStatus.Adjusted)]
    public void RelatedInvoicesNeverEnterAutomaticTotals(string relation, InvoiceLifecycleStatus status)
    {
        var invoice = Parse(Fixture.Replace("</TTChung>", $"<TTHDLQuan><TCHDon>{relation}</TCHDon><SHDCLQuan>000000</SHDCLQuan></TTHDLQuan></TTChung>"));
        Assert.Equal(status, invoice.Detail.Status); Assert.Contains("000000", invoice.Detail.RelatedInvoiceKey); Assert.False(invoice.IncludedInTotals);
    }
    [Fact] public void DiscountsRemainNegativeAndReconciliationFlagsMismatch()
    {
        var invoice = Parse(Fixture.Replace("<TChat>1</TChat>", "<TChat>3</TChat>"));
        Assert.All(invoice.Detail.Items, i => Assert.True(i.TotalAmount < 0)); Assert.Contains("lệch", invoice.ReviewReason);
    }
    [Fact] public async Task AccountCrudTransactionAndRestartPersistence()
    {
        var db = await Database(); buyer.BusinessName = "Tên mới"; await db.SaveAccountsAsync([buyer]);
        var reopened = new WorkspaceDatabase(root); await reopened.InitializeAsync(); Assert.Equal("Tên mới", Assert.Single(await reopened.AccountsAsync()).BusinessName);
        await Assert.ThrowsAsync<InvalidDataException>(() => db.SaveAccountsAsync([new() { TaxCode = "0100000003", BusinessName = "Rollback" }, new() { TaxCode = buyer.TaxCode, BusinessName = "Duplicate" }]));
        Assert.Single(await db.AccountsAsync()); await db.DeleteAccountAsync(buyer.Id); Assert.Empty(await db.AccountsAsync());
    }
    [Fact] public async Task DpapiCiphertextIsPersistedAndNoPasswordInExport()
    {
        var secret = "Synthetic-Password-Only-123";
        var cipher = WindowsCredentialProtector.Protect(secret); Assert.NotEqual(secret, cipher); Assert.Equal(secret, WindowsCredentialProtector.Unprotect(cipher));
        buyer.Credentials.Add(new() { Portal = TaxPortalKind.EInvoice, LoginName = "test", EncryptedPassword = cipher });
        var db = await Database(); Assert.Equal(cipher, Assert.Single(Assert.Single(await db.AccountsAsync()).Credentials).EncryptedPassword);
        Assert.DoesNotContain(secret, Encoding.UTF8.GetString(File.ReadAllBytes(db.DatabasePath)));
        var output = Path.Combine(root, "accounts.xlsx"); await ExcelService.ExportAccountsAsync(output, [buyer], default);
        using var zip = ZipFile.OpenRead(output); foreach (var entry in zip.Entries) { using var reader = new StreamReader(entry.Open()); var text = reader.ReadToEnd(); Assert.DoesNotContain(secret, text); Assert.DoesNotContain(cipher, text); }
    }
    [Fact] public async Task ExportReplacesExistingFileConfirmedInSaveDialog()
    {
        Directory.CreateDirectory(root); var path = Path.Combine(root, "DanhSachHoaDon.xlsx"); File.WriteAllText(path, "old");
        await ExcelService.WriteAsync(path, new[] { new { SoHoaDon = "1" } }, default);
        await ExcelService.WriteAsync(path, new[] { new { SoHoaDon = "2" } }, default);
        Assert.Equal("2", Convert.ToString(((IDictionary<string, object>)MiniExcel.Query(path, useHeaderRow: true).Single())["SoHoaDon"]));
        Assert.Single(Directory.GetFiles(root, "*.xlsx"));
    }
    [Fact] public async Task ExcelPreviewMixedRowsDuplicatesAndTwentyCompanies()
    {
        var db = await Database(); var excel = new ExcelService(db); var path = Path.Combine(root, "import.xlsx");
        var input = Enumerable.Range(10, 20).Select(n => new { MST = $"01000000{n:00}", TenDoanhNghiep = "TEST " + n, DiaChi = "" }).ToList();
        input.Add(new { MST = buyer.TaxCode, TenDoanhNghiep = "Updated", DiaChi = "" }); input.Add(new { MST = "invalid", TenDoanhNghiep = "bad", DiaChi = "" }); input.Add(input[0]);
        MiniExcel.SaveAs(path, input);
        var rows = await excel.PreviewAccountsAsync(path, default); Assert.Equal(2, rows.Count(r => r.Error.Length > 0)); Assert.Single(rows, r => r.Duplicate);
        Assert.Equal(20, await excel.ImportAccountsAsync(rows, false, default)); Assert.Equal(21, (await db.AccountsAsync()).Count);
        await excel.ImportAccountsAsync(rows, true, default); Assert.Equal("Updated", (await db.AccountsAsync()).Single(a => a.Id == buyer.Id).BusinessName);
    }
    [Fact] public async Task BatchErrorIsolationRetryDedupAndMultiCompanyPersistence()
    {
        var db = await Database(); var settings = new AppSettings { InvoiceRoot = Path.Combine(root, "Invoices") }; var runner = new JobRunner(db, parser, new FileStorage(settings));
        var good = Path.Combine(root, "good.xml"); var bad = Path.Combine(root, "bad.xml"); await File.WriteAllTextAsync(good, Fixture); await File.WriteAllTextAsync(bad, "<broken>");
        var job = new BatchJob { AccountId = buyer.Id, Files = [new() { Path = good }, new() { Path = bad }] };
        await runner.RunImportAsync(job, buyer, null, default); Assert.Equal(SyncJobStatus.PartiallyCompleted, job.Status); Assert.Equal(1, job.Completed); Assert.Equal(1, job.Failed);
        Assert.Single(await db.InvoicesAsync(buyer.Id)); await File.WriteAllTextAsync(bad, Fixture.Replace("<SHDon>000001</SHDon>", "<SHDon>000002</SHDon>"));
        await runner.RunImportAsync(job, buyer, null, default); Assert.Equal(SyncJobStatus.Completed, job.Status); Assert.Equal(2, (await db.InvoicesAsync(buyer.Id)).Count);
        var repeated = new BatchJob { AccountId = buyer.Id, Files = [new() { Path = good }] }; await runner.RunImportAsync(repeated, buyer, null, default); Assert.Equal(2, (await db.InvoicesAsync(buyer.Id)).Count);
        var other = new AccountProfile { TaxCode = "0100000001", BusinessName = "TEST seller" }; await db.SaveAccountsAsync([other]);
        await runner.RunImportAsync(new() { AccountId = other.Id, Files = [new() { Path = good }] }, other, null, default);
        var reopened = new WorkspaceDatabase(root); Assert.Single(await reopened.InvoicesAsync(other.Id)); Assert.Equal(2, (await reopened.InvoicesAsync(buyer.Id)).Count);
        Assert.Equal(Encoding.UTF8.GetBytes(Fixture), await File.ReadAllBytesAsync(Assert.Single(await db.InvoicesAsync(other.Id)).Detail.SourceXmlPath!));
    }
    [Fact] public async Task CancelAndCrashRecoveryKeepCheckpoints()
    {
        var db = await Database(); var good = Path.Combine(root, "good.xml"); await File.WriteAllTextAsync(good, Fixture);
        var runner = new JobRunner(db, parser, new FileStorage(new() { InvoiceRoot = Path.Combine(root, "Invoices") }));
        var job = new BatchJob { AccountId = buyer.Id, Files = [new() { Path = good }, new() { Path = good }] };
        using var cts = new CancellationTokenSource();
        await runner.RunImportAsync(job, buyer, new InlineProgress(_ => cts.Cancel()), cts.Token);
        Assert.Equal(SyncJobStatus.Cancelled, job.Status); Assert.Equal(1, job.Completed);
        await runner.RunImportAsync(job, buyer, null, default); Assert.Equal(SyncJobStatus.Completed, job.Status); Assert.Single(await db.InvoicesAsync(buyer.Id));
        job.Status = SyncJobStatus.Running; await db.SaveJobAsync(job); await runner.RecoverAsync(); Assert.Equal(SyncJobStatus.Cancelled, Assert.Single(await db.JobsAsync()).Status);
    }
    [Fact] public async Task ExcelHasTenSheetsNumericMoneyTextIdentifiersAndAllLines()
    {
        Directory.CreateDirectory(root); var path = Path.Combine(root, "report.xlsx"); var invoice = Parse();
        await ExcelService.ExportInvoicesAsync(path, [invoice], null, default);
        Assert.Equal(10, MiniExcel.GetSheetNames(path).Count);
        var summary = ((IEnumerable<dynamic>)MiniExcel.Query(path, true, "TongHop")).Cast<IDictionary<string, object>>().Single();
        Assert.Equal("000001", summary["SoHoaDon"]); Assert.Equal("0100000001", summary["MSTBan"]); Assert.Equal(326.54m, Convert.ToDecimal(summary["ThanhToan"], CultureInfo.InvariantCulture)); Assert.False(Convert.ToBoolean(summary["DuocCongTongDaXacMinh"]));
        var details = ((IEnumerable<dynamic>)MiniExcel.Query(path, true, "ChiTietHangHoa")).Cast<IDictionary<string, object>>().ToList(); Assert.Equal(2, details.Count);
        Assert.Equal(invoice.Detail.SubTotal, details.Sum(d => Convert.ToDecimal(d["TienHang"], CultureInfo.InvariantCulture)));
        Assert.Single(MiniExcel.Query(path, true, "Thue8")); Assert.Single(MiniExcel.Query(path, true, "Thue10")); Assert.Single(MiniExcel.Query(path, true, "CanKiemTra"));
        using var zip = ZipFile.OpenRead(path); var sheet = XDocument.Load(zip.GetEntry("xl/worksheets/sheet1.xml")!.Open()); XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        Assert.Equal("n", sheet.Descendants(ns + "c").Single(c => (string?)c.Attribute("r") == "H2").Attribute("t")?.Value ?? "n");
        // Cột Ngay vẫn là ô ngày (số) nhưng luôn hiện dd/MM/yyyy, không theo vùng của máy mở file.
        Assert.Equal(invoice.Detail.IssueDate, Convert.ToDateTime(summary["Ngay"], CultureInfo.InvariantCulture));
        Assert.Contains("formatCode=\"dd/MM/yyyy\"", new StreamReader(zip.GetEntry("xl/styles.xml")!.Open()).ReadToEnd());
    }
    [Fact] public async Task BackupRestoreAndInvalidBackupDoNotLoseData()
    {
        var db = await Database(); var backup = Path.Combine(root, "backup.db"); db.Backup(backup); await db.DeleteAccountAsync(buyer.Id); Assert.Empty(await db.AccountsAsync());
        db.Restore(backup); Assert.Single(await db.AccountsAsync());
        var invalid = Path.Combine(root, "invalid.db"); await File.WriteAllTextAsync(invalid, "bad"); Assert.ThrowsAny<Exception>(() => db.Restore(invalid)); Assert.Single(await db.AccountsAsync());
    }
    [Fact] public async Task ImmutableStorageRejectsTamperingAndTraversal()
    {
        Directory.CreateDirectory(root); var path = await FileStorage.StoreImmutableAsync([1, 2, 3], root, "original.xml", default);
        await Assert.ThrowsAsync<InvalidDataException>(() => FileStorage.StoreImmutableAsync([1], root, "original.xml", default)); Assert.Equal(new byte[] { 1, 2, 3 }, await File.ReadAllBytesAsync(path));
        await Assert.ThrowsAsync<InvalidDataException>(() => FileStorage.StoreImmutableAsync([1], root, "../escape.xml", default));
    }
    [Fact] public async Task ConflictingInvoiceDoesNotOverwriteTheFirst()
    {
        var db = await Database(); var invoice = Parse(); invoice.Detail.SourceXmlPath = "synthetic.xml"; await db.SaveInvoiceAsync(invoice);
        var conflict = Parse(Fixture.Replace("Hàng kiểm thử 8%", "Nội dung khác")); conflict.Detail.SourceXmlPath = "other.xml";
        await Assert.ThrowsAsync<InvalidDataException>(() => db.SaveInvoiceAsync(conflict)); Assert.Equal(invoice.Hash, Assert.Single(await db.InvoicesAsync(buyer.Id)).Hash);
    }
    [Fact] public async Task ValidationFailureInBatchDoesNotStopFollowingFiles()
    {
        var db = await Database(); var invalid = Path.Combine(root, "invalid.xml"); var valid = Path.Combine(root, "valid.xml");
        await File.WriteAllTextAsync(invalid, Fixture.Replace("2.0.1", "99.0")); await File.WriteAllTextAsync(valid, Fixture);
        var runner = new JobRunner(db, parser, new FileStorage(new() { InvoiceRoot = Path.Combine(root, "Invoices") }));
        var job = new BatchJob { AccountId = buyer.Id, Files = [new() { Path = invalid }, new() { Path = valid }] };
        await runner.RunImportAsync(job, buyer, null, default); Assert.Equal(1, job.Failed); Assert.Equal(1, job.Completed); Assert.Equal(SyncJobStatus.PartiallyCompleted, job.Status);
    }
    [Fact] public async Task AdjustmentComparisonFollowsCustomerTemplate()
    {
        Directory.CreateDirectory(root); var path = Path.Combine(root, "sosanh.xlsx");
        static InvoiceMetadata Invoice(string number, DateTime date, decimal total, InvoiceMetadata? original = null) => new() { Direction = InvoiceDirection.Incoming, InvoiceTemplate = "1", InvoiceSymbol = "C26MXC", InvoiceNumber = number, IssueDate = date, SellerName = "NCC", TotalAmount = total, Original = original, StatusText = "Hóa đơn đã bị điều chỉnh" };
        // Như dòng mẫu của khách hàng: HĐ 14 ngày 22/09 điều chỉnh HĐ 12 ngày 14/09; HĐ 15 trỏ về HĐ gốc ngoài kỳ đã tải.
        var adjusting = Invoice("14", new(2026, 9, 22), -11_000_000, Invoice("12", new(2026, 9, 14), 0));
        await ExcelService.ExportAdjustmentsAsync(path, [(adjusting, Invoice("12", new(2026, 9, 14), 11_000_000)), (Invoice("15", new(2026, 9, 23), 5, Invoice("3", default, 0)), null)], new(2026, 9, 23, 19, 50, 0), default);
        Assert.Equal(["So sánh HĐ điều chỉnh"], MiniExcel.GetSheetNames(path));
        Assert.Equal("BÁO CÁO SO SÁNH HÓA ĐƠN ĐÃ BỊ ĐIỀU CHỈNH VỚI HÓA ĐƠN ĐIỀU CHỈNH", ((IDictionary<string, object>)MiniExcel.Query(path).First())["A"]);
        var rows = ((IEnumerable<dynamic>)MiniExcel.Query(path, startCell: "A7")).Cast<IDictionary<string, object>>().ToList();
        decimal Number(object value) => Convert.ToDecimal(value, CultureInfo.InvariantCulture);
        Assert.Equal((14m, 12m, 9m, 3m, 8m, -22_000_000m), (Number(rows[0]["C"]), Number(rows[0]["J"]), Number(rows[0]["P"]), Number(rows[0]["Q"]), Number(rows[0]["S"]), Number(rows[0]["V"])));
        Assert.Equal("Có chênh lệch số tiền; Lệch 8 ngày", rows[0]["X"]);
        Assert.True(string.IsNullOrEmpty(Convert.ToString(rows[1]["O"])) && string.IsNullOrEmpty(Convert.ToString(rows[1]["K"])));
        Assert.StartsWith("HĐ gốc không có trong danh sách đã tải", (string)rows[1]["X"]);
        using var zip = ZipFile.OpenRead(path); var sheet = new StreamReader(zip.GetEntry("xl/worksheets/sheet1.xml")!.Open()).ReadToEnd();
        Assert.Contains("<mergeCell ref=\"B5:H5\"/>", sheet); // giữ tiêu đề nhóm gộp ô của mẫu
    }
    [Fact] public async Task CancelledExportDoesNotPublishPartialWorkbook()
    {
        Directory.CreateDirectory(root); var path = Path.Combine(root, "cancelled.xlsx"); using var cts = new CancellationTokenSource(); cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ExcelService.ExportInvoicesAsync(path, [Parse()], null, cts.Token)); Assert.False(File.Exists(path));
    }
    [Fact] public async Task FilingAndMappingStayWithinAccountAndSurviveRestart()
    {
        var db = await Database(); var other = new AccountProfile { TaxCode = "0100000003", BusinessName = "TEST" }; await db.SaveAccountsAsync([other]);
        var source = Path.Combine(root, "filing.xml"); await File.WriteAllTextAsync(source, "<!-- TEST DATA --><Filing />");
        var path = await DocumentService.ImportFilingAsync(source, root, buyer.Id, default);
        await db.SaveFilingAsync(new() { AccountId = buyer.Id, Code = "TEST", Period = "2026", Status = "Đã nộp (người dùng)", Path = path, Hash = Path.GetFileNameWithoutExtension(path) });
        await db.SaveMappingsAsync(buyer.Id, [new() { DebitAccount = "156", CreditAccount = "331" }]);
        var reopened = new WorkspaceDatabase(root); Assert.Single(await reopened.FilingsAsync(buyer.Id)); Assert.Empty(await reopened.FilingsAsync(other.Id)); Assert.Single(await reopened.MappingsAsync(buyer.Id)); Assert.Empty(await reopened.MappingsAsync(other.Id));
    }
    [Fact] public void HtmlEscapesUntrustedInvoiceFields()
    {
        var invoice = Parse(); invoice.Detail.SellerName = "<script>alert(1)</script>"; invoice.Detail.Items[0].ProductName = "<img src='https://test' onerror='attack()'>";
        var html = DocumentService.RenderHtml(invoice); Assert.DoesNotContain("<script>", html); Assert.DoesNotContain("<img", html); Assert.Contains("&lt;script&gt;", html); Assert.Contains("default-src 'none'", html);
    }
    [Fact] public async Task PdfMergePreservesOrderAndSources()
    {
        Directory.CreateDirectory(root); var files = new List<string>();
        foreach (var width in new[] { 300, 500 }) { var path = Path.Combine(root, width + ".pdf"); using var pdf = new PdfDocument(); pdf.AddPage().Width = PdfSharp.Drawing.XUnit.FromPoint(width); pdf.Save(path); files.Add(path); }
        var output = Path.Combine(root, "merged.pdf"); await DocumentService.MergePdfAsync(files, output, default);
        using var merged = PdfReader.Open(output, PdfDocumentOpenMode.Import); Assert.Equal(2, merged.PageCount); Assert.Equal(300, merged.Pages[0].Width.Point); Assert.Equal(500, merged.Pages[1].Width.Point); Assert.All(files, p => Assert.True(File.Exists(p)));
    }
    public void Dispose()
    {
        var safeRoot = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "VnEinvoiceTests")) + Path.DirectorySeparatorChar;
        if (Path.GetFullPath(root).StartsWith(safeRoot, StringComparison.OrdinalIgnoreCase) && Directory.Exists(root)) Directory.Delete(root, true);
    }
    private sealed class InlineProgress(Action<JobProgress> action) : IProgress<JobProgress> { public void Report(JobProgress value) => action(value); }
}
