using System.IO;
using System.Text;
using VnEinvoice.Application;
using VnEinvoice.Infrastructure;
using Xunit;
using static VnEinvoice.Integration.Tests.DvcFixtures;

namespace VnEinvoice.Integration.Tests;

public sealed class DvcHtmlTests
{
    [Fact]
    public void DossierRows_ReadsColumns_IgnoringCommentedCells()
    {
        var html = SearchResult(1, 1, 2, ReturnRow + ExtensionRow);

        var rows = DvcHtml.DossierRows(html);

        Assert.Equal([ReturnId, ExtensionId], rows.Select(r => r.TransactionId));
        var first = rows[0];
        Assert.Equal("04/GTGT - TỜ KHAI THUẾ GIÁ TRỊ GIA TĂNG mẫu số 04/GTGT (TT80/2021)", first.FormName);
        Assert.Equal("04/GTGT", first.FormCode);
        Assert.Equal("1.007022 - Khai thuế giá trị gia tăng đối với phương pháp trực tiếp trên doanh thu", first.Procedure);
        Assert.Equal(("Q3/2026", "Chính thức", 1, 0), (first.Period, first.FilingKind, first.SubmissionCount, first.SupplementNumber));
        Assert.Equal(new DateTime(2026, 10, 12, 13, 35, 0), first.SubmittedAt);
        Assert.Equal(("00000 - Thuế cơ sở kiểm thử", "Đã chấp nhận"), (first.TaxOffice, first.PortalStatus));
        Assert.Equal("GDNGHNT26", rows[1].FormCode);
        Assert.Equal((1, 1, 2), (DvcHtml.PageInfo(html)!.Page, DvcHtml.PageInfo(html)!.TotalPages, DvcHtml.PageInfo(html)!.TotalRecords));
        var later = DvcHtml.DossierRows(SearchResult(2, 2, 11, LaterRow)).Single();
        Assert.Equal(("Bổ sung", 2, 1), (later.FilingKind, later.SubmissionCount, later.SupplementNumber));
        Assert.Equal(2, DvcHtml.PageInfo(SearchResult(2, 2, 11, LaterRow))!.Page);
    }

    [Fact]
    public void DossierRows_NoData_IsEmpty_ButUnknownPageOrBadIdThrows()
    {
        Assert.Empty(DvcHtml.DossierRows(EmptyResult));
        Assert.Equal((0, 0), (DvcHtml.PageInfo(EmptyResult)!.TotalPages, DvcHtml.PageInfo(EmptyResult)!.TotalRecords));
        Assert.Throws<InvalidDataException>(() => DvcHtml.DossierRows("<html><body>Đăng nhập</body></html>"));
        Assert.Null(DvcHtml.PageInfo("<html></html>"));
        Assert.Throws<InvalidDataException>(() => DvcHtml.DossierRows(SearchResult(1, 1, 1, ReturnRow.Replace(ReturnId, "../../x"))));
        // Thiếu cột so với mẫu: không đoán vị trí cột.
        Assert.Throws<InvalidDataException>(() => DvcHtml.DossierRows(SearchResult(1, 1, 1, "<tr><td>1</td><td></td><td>" + ReturnId + "</td></tr>")));
    }

    [Fact]
    public void DossierDetail_ReadsCsrfKindAndNotices()
    {
        var detail = DvcHtml.DossierDetail(DetailPage("csrf-detail", ReturnId, false,
            ("10820260000000001", "V/v: Tiếp nhận hồ sơ thuế điện tử TT19", "13:35 12/10/2026"),
            ("10820260000000002", "V/v: Xác nhận nộp hồ sơ thuế điện tử TT19", "03:01 13/10/2026")), ReturnId);

        Assert.Equal("csrf-detail", detail.Csrf);
        Assert.False(detail.FromEtax);
        Assert.Equal(["10820260000000001", "10820260000000002"], detail.Notices.Select(n => n.Id));
        Assert.Equal("V/v: Xác nhận nộp hồ sơ thuế điện tử TT19", detail.Notices[1].Title);
        Assert.Equal(new DateTime(2026, 10, 13, 3, 1, 0), detail.Notices[1].SentAt);
        Assert.Empty(DvcHtml.DossierDetail(DetailPage("c", ReturnId), ReturnId).Notices);
        Assert.True(DvcHtml.DossierDetail(DetailPage("c", ReturnId, true), ReturnId).FromEtax);
        // Trang của hồ sơ khác hoặc không có nút tải: không tải nhầm.
        Assert.Throws<InvalidDataException>(() => DvcHtml.DossierDetail(DetailPage("c", ExtensionId), ReturnId));
        Assert.Throws<InvalidDataException>(() => DvcHtml.DossierDetail(DetailPage("c", ReturnId, false, ("12a", "x", "13:35 12/10/2026")), ReturnId));
    }

    [Fact]
    public void Ids_AllowPortalDossierCodesOnly()
    {
        Assert.True(DvcHtml.IsDossierId("G12.18-261012-00097884"));
        Assert.True(DvcHtml.IsDossierId("11220260000000001"));
        foreach (var bad in new[] { "", "..", "a..b", "../x", "a/b", "a\\b", ".hidden", "a b", "G12.18-261012-00097884&x=1", new string('1', 41) })
            Assert.False(DvcHtml.IsDossierId(bad), bad);
        Assert.False(DvcHtml.IsId("G12"));
    }

    [Fact]
    public async Task TaxReturnFiles_ExtractsDossierZipChecksTaxCodeAndNeverOverwrites()
    {
        var root = Path.Combine(Path.GetTempPath(), "VnEinvoiceTests", Guid.NewGuid().ToString("N"));
        try
        {
            var filing = new FilingRecord { TransactionId = ReturnId, SubmittedAt = new(2026, 10, 12) };
            var folder = TaxReturnFiles.Folder(root, TaxCode, filing);
            Assert.Equal(Path.Combine(root, TaxCode, "ToKhai", "2026", ReturnId), folder);

            var zip = new PortalFile(".zip", DossierZip(ReturnId));
            var path = await TaxReturnFiles.StoreDossierAsync(folder, ReturnId, zip, TaxCode, default);
            Assert.Equal(Path.Combine(folder, $"ToKhai_{ReturnId}.xml"), path);
            Assert.Contains("<mst>" + TaxCode + "</mst>", File.ReadAllText(path));
            Assert.Equal(path, await TaxReturnFiles.StoreDossierAsync(folder, ReturnId, zip, TaxCode, default)); // tải lại cùng nội dung: giữ nguyên

            // Zip nhiều tệp: tờ khai XML là tệp chính, tệp kèm theo đặt tên theo thứ tự.
            var many = new PortalFile(".zip", DossierZip(ExtensionId, ($"files_{ExtensionId}_0.pdf", "%PDF-1.4"), ($"files_{ExtensionId}_1.xml", ReturnXml(TaxCode))));
            var other = Path.Combine(root, "other");
            Assert.Equal(Path.Combine(other, $"ToKhai_{ExtensionId}_2.xml"), await TaxReturnFiles.StoreDossierAsync(other, ExtensionId, many, TaxCode, default));
            Assert.True(File.Exists(Path.Combine(other, $"ToKhai_{ExtensionId}_1.pdf")));

            await TaxReturnFiles.StoreAsync(folder, "ThongBao", "10820260000000001", new(".xml", Encoding.UTF8.GetBytes(NoticeXml(TaxCode))), TaxCode, default);
            // Hồ sơ của MST khác, XML hỏng, zip hỏng hoặc rỗng: không lưu tệp nào.
            var wrong = await Assert.ThrowsAsync<InvalidDataException>(() => TaxReturnFiles.StoreDossierAsync(folder, LaterId, new(".zip", DossierZip(LaterId, ("a.xml", ReturnXml("0100000002")))), TaxCode, default));
            Assert.Contains("0100000002", wrong.Message);
            await Assert.ThrowsAsync<InvalidDataException>(() => TaxReturnFiles.StoreDossierAsync(folder, LaterId, new(".zip", DossierZip(LaterId, ("a.xml", "<a><b></a>"))), TaxCode, default));
            await Assert.ThrowsAsync<InvalidDataException>(() => TaxReturnFiles.StoreDossierAsync(folder, LaterId, new(".zip", [1, 2, 3, 4]), TaxCode, default));
            var empty = await Assert.ThrowsAsync<InvalidDataException>(() => TaxReturnFiles.StoreDossierAsync(folder, LaterId, new(".zip", EmptyZip()), TaxCode, default));
            Assert.Contains("không có tệp", empty.Message);
            await Assert.ThrowsAsync<InvalidDataException>(() => TaxReturnFiles.StoreAsync(folder, "ToKhai", "..\\x", new(".xml", Encoding.UTF8.GetBytes(ReturnXml(TaxCode))), TaxCode, default));
            Assert.Equal(2, Directory.GetFiles(folder).Length);
            // File đã lưu khác nội dung: không ghi đè.
            await Assert.ThrowsAsync<InvalidDataException>(() => TaxReturnFiles.StoreDossierAsync(folder, ReturnId, new(".zip", DossierZip(ReturnId, ($"files_{ReturnId}_0.xml", ReturnXml(TaxCode) + " "))), TaxCode, default));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }
}
