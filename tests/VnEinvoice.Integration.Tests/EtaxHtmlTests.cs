using System.IO;
using System.Text;
using VnEinvoice.Application;
using VnEinvoice.Infrastructure;
using Xunit;
using static VnEinvoice.Integration.Tests.EtaxFixtures;

namespace VnEinvoice.Integration.Tests;

[Trait("Category", "Integration")]
public sealed class EtaxHtmlTests
{
    [Fact]
    public void ReturnRows_ReadsMainRowsAttachmentsAndRowsWithoutFile_IgnoringCommentedColumn()
    {
        var html = SearchPage(6, Row(1, "11320260000000001", "TT133_VuaVaNho_LT_B01a-Bộ báo cáo tài chính", "2025", "Chính thức", 2, 0, "23/03/2026 08:28:48", "Chấp nhận việc nộp HSKT điện tử")
            + AttachmentRow("1.1", "11220260000000002", "B01A-TM_TT133-Thuyết minh báo cáo tài chính", "23/03/2026 08:30:50")
            + Row(2, "11220260000000003", "05/QTT-TNCN-TỜ KHAI QUYẾT TOÁN THUẾ THU NHẬP CÁ NHÂN (TT80/2021)", "2025", "Bổ sung", 1, 1, "20/03/2026 21:28:36", "Cơ quan thuế chấp nhận hồ sơ khai thuế điện tử của NNT", hasFile: false),
            page: 1, pages: 2, total: 12);

        var rows = EtaxHtml.ReturnRows(html);

        Assert.Equal(2, rows.Count);
        var report = rows[0];
        Assert.Equal("11320260000000001", report.TransactionId);
        Assert.Equal("TT133_VuaVaNho_LT_B01a", report.FormCode);
        Assert.Equal(("2025", "Chính thức", 2, 0), (report.Period, report.FilingKind, report.SubmissionCount, report.SupplementNumber));
        Assert.Equal(new DateTime(2026, 3, 23, 8, 28, 48), report.SubmittedAt);
        Assert.Equal("Thuế cơ sở kiểm thử", report.TaxOffice);
        // Cột trạng thái lấy đúng ô sau "Nơi nộp", không phải ô nằm trong comment.
        Assert.Equal("Chấp nhận việc nộp HSKT điện tử", report.PortalStatus);
        Assert.True(report.HasFile);
        var attachment = Assert.Single(report.Attachments);
        Assert.Equal(("11220260000000002", "B01A-TM_TT133-Thuyết minh báo cáo tài chính"), (attachment.Id, attachment.Name));
        Assert.False(rows[1].HasFile);
        Assert.Equal(("05/QTT-TNCN", "Bổ sung", 1), (rows[1].FormCode, rows[1].FilingKind, rows[1].SupplementNumber));
        Assert.Empty(rows[1].Attachments);
        Assert.Equal(new EtaxHtml.Paging(1, 2, 12), EtaxHtml.PageInfo(html));
        Assert.EndsWith("dse_nextEventName=query&", EtaxHtml.GotoUrl(html));
    }

    [Fact]
    public void ReturnRows_NoResultsMessage_IsEmpty_ButUnknownPageThrows()
    {
        Assert.Empty(EtaxHtml.ReturnRows(SearchPage(6, empty: true)));
        Assert.Null(EtaxHtml.PageInfo(SearchPage(6, empty: true)));
        // Trang khác mẫu (vd. lỗi hệ thống) không được hiểu là "không có tờ khai".
        Assert.Throws<InvalidDataException>(() => EtaxHtml.ReturnRows("<html><body>Hệ thống đang bảo trì</body></html>"));
        Assert.Throws<InvalidDataException>(() => EtaxHtml.ReturnRows(SearchPage(6, "<tr><td>1</td><td>123</td></tr>")));
        Assert.Throws<InvalidDataException>(() => EtaxHtml.ReturnRows(SearchPage(6, Row(1, "12AB", "04/GTGT-TỜ KHAI", "Q1/2026", "Chính thức", 1, 0, "", ""))));
    }

    [Fact]
    public void NoticeRows_ReadIdNumberTitleAndDate()
    {
        var html = NoticePage(9, ("11200000000000001", "0001/2026/TB-TĐT", "V/v: Xác nhận nộp hồ sơ thuế điện tử TT19", "07/07/2026 16:05:46"),
            ("11200000000000002", "0707090509333/2026/TB-TĐT", "V/v: Tiếp nhận hồ sơ thuế điện tử TT19", "07/07/2026 09:05:09"));

        var notices = EtaxHtml.NoticeRows(html);

        Assert.Equal(2, notices.Count);
        Assert.Equal(new TaxNoticeItem("11200000000000001", "0001/2026/TB-TĐT", "V/v: Xác nhận nộp hồ sơ thuế điện tử TT19", new DateTime(2026, 7, 7, 16, 5, 46)), notices[0]);
        Assert.Equal(new EtaxHtml.Paging(1, 1, 2), EtaxHtml.PageInfo(html));
        Assert.Throws<InvalidDataException>(() => EtaxHtml.NoticeRows("<html>khác mẫu</html>"));
    }

    [Fact]
    public void Pages_FormsRedirectsAndMarkers()
    {
        Assert.Equal("csrf-1", EtaxHtml.MetaCsrf(LoginPage("csrf-1")));
        Assert.Equal((TaxCode, "CÔNG TY KIỂM THỬ & DỊCH VỤ"), EtaxHtml.LoggedInCompany(HomePage("x")));
        Assert.Null(EtaxHtml.LoggedInCompany(LoginPage("x")));
        Assert.StartsWith("/etaxnnt/Request?&dse_sessionId=" + SessionId, EtaxHtml.ScriptRedirect(JumpPage));
        var auto = AutoSubmit("corpUserLoginProc", "startSSO_TTHC", 2);
        Assert.True(EtaxHtml.AutoSubmits(auto, "mainForm"));
        Assert.Null(EtaxHtml.OperationOverride(auto, "mainForm"));
        Assert.Equal("corpUserLoginProc", EtaxHtml.Form(auto, "mainForm")!.Fields["dse_operationName"]);
        var redirect = AutoSubmit("retailIndexProc", "start", 4, "traCuuToKhaiProc");
        Assert.True(EtaxHtml.AutoSubmits(redirect, "mainForm"));
        Assert.Equal("traCuuToKhaiProc", EtaxHtml.OperationOverride(redirect, "mainForm"));
        var search = EtaxHtml.Form(SearchPage(5), "traCuuKhaiForm")!;
        Assert.Equal("/etaxnnt/Request", search.Action);
        Assert.Equal((SessionId, ProcessorId, "5"), (search.Fields["dse_sessionId"], search.Fields["dse_processorId"], search.Fields["dse_pageId"]));
        Assert.False(search.Fields.ContainsKey("kyKKhaiTuKyMQ")); // input trong comment HTML
        Assert.True(EtaxHtml.IsSessionTimeout(TimeoutPage));
        Assert.True(EtaxHtml.IsFileMissing(MissingFilePage(7)));
        Assert.False(EtaxHtml.IsFileMissing(SearchPage(7)));
    }

    [Fact]
    public async Task TaxReturnFiles_ChecksTaxCodeAndStoresImmutableUnderTransactionFolder()
    {
        var root = Path.Combine(Path.GetTempPath(), "VnEinvoiceTests", Guid.NewGuid().ToString("N"));
        try
        {
            var filing = new FilingRecord { TransactionId = "11220260000000001", SubmittedAt = new(2026, 4, 5) };
            var folder = TaxReturnFiles.Folder(root, TaxCode, filing);
            Assert.Equal(Path.Combine(root, TaxCode, "ToKhai", "2026", "11220260000000001"), folder);

            var xml = new PortalFile(".xml", Encoding.UTF8.GetBytes(ReturnXml(TaxCode)));
            var path = await TaxReturnFiles.StoreAsync(folder, "ToKhai", filing.TransactionId, xml, TaxCode, default);
            Assert.Equal(Path.Combine(folder, "ToKhai_11220260000000001.xml"), path);
            Assert.Equal(path, await TaxReturnFiles.StoreAsync(folder, "ToKhai", filing.TransactionId, xml, TaxCode, default));
            await TaxReturnFiles.StoreAsync(folder, "ThongBao", "11200000000000001", new(".xml", Encoding.UTF8.GetBytes(NoticeXml(TaxCode))), TaxCode, default);
            await TaxReturnFiles.StoreAsync(folder, "PhuLuc", "11220260000000002", new(".xls", [0xD0, 0xCF, 0x11, 0xE0]), TaxCode, default);

            // Hồ sơ của MST khác hoặc XML hỏng: không lưu.
            var other = await Assert.ThrowsAsync<InvalidDataException>(() => TaxReturnFiles.StoreAsync(folder, "ThongBao", "11200000000000009", new(".xml", Encoding.UTF8.GetBytes(NoticeXml("0100000002"))), TaxCode, default));
            Assert.Contains("0100000002", other.Message);
            await Assert.ThrowsAsync<InvalidDataException>(() => TaxReturnFiles.StoreAsync(folder, "ToKhai", "11220260000000003", new(".xml", Encoding.UTF8.GetBytes("<a><b></a>")), TaxCode, default));
            await Assert.ThrowsAsync<InvalidDataException>(() => TaxReturnFiles.StoreAsync(folder, "ToKhai", "..\\x", xml, TaxCode, default));
            Assert.Equal(3, Directory.GetFiles(folder).Length);
            // File đã lưu khác nội dung: không ghi đè.
            await Assert.ThrowsAsync<InvalidDataException>(() => TaxReturnFiles.StoreAsync(folder, "ToKhai", filing.TransactionId, new(".xml", Encoding.UTF8.GetBytes(ReturnXml(TaxCode) + " ")), TaxCode, default));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }
}
