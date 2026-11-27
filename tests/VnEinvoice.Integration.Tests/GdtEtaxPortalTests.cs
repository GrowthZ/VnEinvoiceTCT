using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using VnEinvoice.Core.Networking;
using VnEinvoice.Infrastructure;
using Xunit;
using static VnEinvoice.Integration.Tests.EtaxFixtures;

namespace VnEinvoice.Integration.Tests;

[Trait("Category", "Integration")]
public sealed class GdtEtaxPortalTests
{
    private const string Password = "mật-khẩu tổng hợp";

    [Fact]
    public async Task LoginSsoSearchAndDownload_FollowsVerifiedPortalFlow()
    {
        var portal = new EtaxPortalHandler();
        using var client = new GdtEtaxPortal(_ => portal, TimeSpan.Zero);

        var captcha = await client.GetCaptchaAsync(default);
        Assert.Equal(EtaxPortalHandler.Png, captcha);
        await client.LoginAsync(" 0100000001-QL ", Password, " abc12 ", default);

        Assert.True(client.IsReady);
        Assert.Equal((TaxCode, "CÔNG TY KIỂM THỬ & DỊCH VỤ"), (client.TaxCode, client.CompanyName));
        var login = Assert.Single(portal.Requests, r => r.Path == "/tthc/loginLDAP");
        Assert.Equal("csrf-before-login", login.Csrf);
        Assert.Equal("0100000001-QL", login.Form["tenDN"]);
        Assert.Equal(Password, Encoding.UTF8.GetString(Convert.FromBase64String(login.Form["matKhau"]))); // btoa(UTF-8) như frontend
        Assert.Equal(("DN", "abc12"), (login.Form["doiTuong"], login.Form["captcha"]));
        Assert.Equal("csrf-after-login", Assert.Single(portal.Requests, r => r.Path == "/tthc/sso/redirect-to-service").Csrf);
        // Trang plugin ký số được vượt bằng đúng sự kiện frontend gọi khi plugin trả lời.
        Assert.Contains(portal.Requests, r => r.Form.GetValueOrDefault("dse_operationName") == "corporateHomeProc" && r.Form["dse_nextEventName"] == "startTTHC");
        Assert.All(portal.Requests, r => Assert.True(r.Host is GdtEtaxPortal.PublicServicesHost or GdtEtaxPortal.EtaxHost));

        var first = await client.SearchAsync(new(2026, 1, 1), new(2026, 11, 28), 1, default);
        var query = portal.Requests.Last();
        Assert.Equal(("query", "01/01/2026", "28/11/2026", "00"), (query.Form["dse_nextEventName"], query.Form["qryFromDate"], query.Form["qryToDate"], query.Form["maTKhai"]));
        Assert.Equal(("5", SessionId, ProcessorId), (query.Form["dse_pageId"], query.Form["dse_sessionId"], query.Form["dse_processorId"]));
        Assert.Equal((1, 2, 3), (first.Page, first.TotalPages, first.TotalRecords));
        Assert.Equal(["11220260000000001", "11220260000000009"], first.Items.Select(i => i.TransactionId));
        var second = await client.SearchAsync(new(2026, 1, 1), new(2026, 11, 28), 2, default);
        Assert.EndsWith("&pn=2", portal.Requests.Last().Query);
        Assert.Contains("dse_pageId=6", portal.Requests.Last().Query); // trang 2 theo aGotoURL của trang 1
        Assert.Equal("11320260000000003", Assert.Single(second.Items).TransactionId);

        // Dòng 11220260000000001 nằm ở trang 1, trang đang mở là trang 2: client tra lại đúng mã giao dịch rồi mới tải.
        var file = await client.DownloadReturnAsync("11220260000000001", default);
        Assert.Equal(".xml", file!.Extension);
        Assert.Contains("<mst>" + TaxCode + "</mst>", Encoding.UTF8.GetString(file.Content));
        var reselect = portal.Requests[^2];
        Assert.Equal(("query", "11220260000000001", "01/01/2026", DateTime.Today.ToString("dd/MM/yyyy")), (reselect.Form["dse_nextEventName"], reselect.Form["ma_gd"], reselect.Form["qryFromDate"], reselect.Form["qryToDate"]));
        Assert.Contains("dse_nextEventName=downTkhai&messageId=11220260000000001", portal.Requests.Last().Query);
        var requests = portal.Requests.Count;
        Assert.Equal(".xls", (await client.DownloadAttachmentAsync("11220260000000001", "11220260000000002", default))!.Extension);
        Assert.Equal(requests + 1, portal.Requests.Count); // phụ lục đã nằm trong kết quả đang mở: không tra lại
        Assert.Null(await client.DownloadReturnAsync("11220260000000009", default)); // "Không tìm thấy tệp"
        await Assert.ThrowsAsync<InvalidDataException>(() => client.DownloadAttachmentAsync("11220260000000001", "11220260000000077", default));

        var notices = await client.NoticesAsync("11220260000000001", default);
        Assert.Equal(["11200000000000001", "11200000000000002"], notices.Select(n => n.Id));
        var notice = await client.DownloadNoticeAsync("11220260000000001", "11200000000000002", default);
        Assert.Contains("<maNNhan>", Encoding.UTF8.GetString(notice!.Content));
        var download = portal.Requests.Last();
        Assert.Equal(("dsTBaoViewPage", "download", "11200000000000002"), (download.Form["dse_processorState"], download.Form["dse_nextEventName"], download.Form["messageId"]));
        await Assert.ThrowsAsync<InvalidDataException>(() => client.DownloadReturnAsync("1&dse_nextEventName=x", default));
        await Assert.ThrowsAsync<InvalidDataException>(() => client.DownloadReturnAsync("123", default)); // không theo mẫu 17 số: không đoán năm

        await client.LogoutAsync();
        Assert.Equal("csrf-after-login", Assert.Single(portal.Requests, r => r.Path == "/tthc/logout").Csrf);
        Assert.False(client.IsReady);
    }

    [Fact]
    public async Task Login_WrongCaptcha_SendsOnePostAndExplainsCaptcha()
    {
        var portal = new EtaxPortalHandler { LoginBody = """{"status":"999","desc":"Mã captcha không đúng, vui lòng thử lại."}""" };
        using var client = new GdtEtaxPortal(_ => portal, TimeSpan.Zero);
        await client.GetCaptchaAsync(default);

        var error = await Assert.ThrowsAsync<InvalidDataException>(() => client.LoginAsync("0100000001-QL", Password, "wrong", default));

        Assert.Contains("CAPTCHA", error.Message);
        Assert.DoesNotContain(Password, error.Message);
        Assert.Single(portal.Requests, r => r.Path == "/tthc/loginLDAP");
        Assert.DoesNotContain(portal.Requests, r => r.Host == GdtEtaxPortal.EtaxHost);
        Assert.False(client.IsReady);
        await Assert.ThrowsAsync<AuthenticationRequiredException>(() => client.SearchAsync(new(2026, 1, 1), new(2026, 1, 31), 1, default));
    }

    [Fact]
    public async Task Login_OtherPortalMessage_IsShownWithoutEchoingPassword()
    {
        var portal = new EtaxPortalHandler { LoginBody = $$"""{"status":"999","desc":"Sai {{Password}}"}""" };
        using var client = new GdtEtaxPortal(_ => portal, TimeSpan.Zero);
        await client.GetCaptchaAsync(default);

        var error = await Assert.ThrowsAsync<InvalidDataException>(() => client.LoginAsync("0100000001-QL", Password, "abc12", default));

        Assert.DoesNotContain(Password, error.Message);
        Assert.Contains("không rõ lý do", error.Message);
    }

    [Fact]
    public async Task SsoUrlOutsideEtaxHost_IsRejectedWithoutFollowing()
    {
        var portal = new EtaxPortalHandler { SsoTarget = "https://example.invalid/etaxnnt/?code=x" };
        using var client = new GdtEtaxPortal(_ => portal, TimeSpan.Zero);
        await client.GetCaptchaAsync(default);

        await Assert.ThrowsAsync<InvalidDataException>(() => client.LoginAsync("0100000001-QL", Password, "abc12", default));

        Assert.DoesNotContain(portal.Requests, r => r.Host is not (GdtEtaxPortal.PublicServicesHost or GdtEtaxPortal.EtaxHost));
        Assert.False(client.IsReady);
    }

    [Fact]
    public async Task ExpiredEtaxSession_RequiresLoginAgain()
    {
        var portal = new EtaxPortalHandler();
        using var client = new GdtEtaxPortal(_ => portal, TimeSpan.Zero);
        await client.GetCaptchaAsync(default);
        await client.LoginAsync("0100000001-QL", Password, "abc12", default);
        portal.Expired = true;

        await Assert.ThrowsAsync<AuthenticationRequiredException>(() => client.SearchAsync(new(2026, 1, 1), new(2026, 1, 31), 1, default));
        Assert.False(client.IsReady);
        await Assert.ThrowsAsync<AuthenticationRequiredException>(() => client.DownloadReturnAsync("11220260000000001", default));
    }

    [Fact]
    public async Task EmptySearch_ReturnsNoRows()
    {
        var portal = new EtaxPortalHandler { Empty = true };
        using var client = new GdtEtaxPortal(_ => portal, TimeSpan.Zero);
        await client.GetCaptchaAsync(default);
        await client.LoginAsync("0100000001-QL", Password, "abc12", default);

        var page = await client.SearchAsync(new(2026, 1, 1), new(2026, 11, 28), 1, default);

        Assert.Empty(page.Items);
        Assert.Equal(0, page.TotalRecords);
    }

    [Fact]
    public async Task LoginPortalAdapter_ReturnsPngCaptchaAndProfile_AndKeepsSessionOnlyWhenPreserved()
    {
        var accountId = Guid.NewGuid();
        using var sessions = new EtaxSessions(_ => new EtaxPortalHandler());
        using (var login = new GdtEtaxLoginPortal(sessions))
        {
            var captcha = await login.GetCaptchaAsync(default);
            Assert.Equal(EtaxPortalHandler.Png, captcha.Png);
            var profile = await login.LoginAsync("0100000001-QL", Password, captcha.Key, "abc12", default);
            Assert.Equal(TaxCode, profile.TaxCode);
            login.PreserveSession(accountId);
        }
        Assert.NotNull(sessions.Get(accountId));
        sessions.Remove(accountId);
        Assert.Null(sessions.Get(accountId));
    }

    internal sealed record Recorded(string Method, string Host, string Path, string Query, string? Csrf, Dictionary<string, string> Form);

    /// <summary>Giả lập dichvucong + thuedientu theo luồng đã quan sát; trả trang tổng hợp, không gọi mạng.</summary>
    internal sealed class EtaxPortalHandler : HttpMessageHandler
    {
        public static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3];
        public List<Recorded> Requests { get; } = [];
        public string LoginBody { get; set; } = """{"status":"200"}""";
        public string SsoTarget { get; set; } = "https://thuedientu.gdt.gov.vn/etaxnnt/?vnconnect=SSOTHUE&code=synthetic-code&module=360103";
        public bool Expired { get; set; }
        public bool Empty { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var uri = request.RequestUri!;
            var form = request.Content is FormUrlEncodedContent content
                ? (await content.ReadAsStringAsync(ct)).Split('&', StringSplitOptions.RemoveEmptyEntries).Select(p => p.Split('=', 2)).ToDictionary(p => WebUtility.UrlDecode(p[0]), p => WebUtility.UrlDecode(p[1]))
                : [];
            var csrf = request.Headers.TryGetValues("X-XSRF-TOKEN", out var values) ? values.Single() : null;
            Requests.Add(new(request.Method.Method, uri.Host, uri.AbsolutePath, uri.Query, csrf, form));
            Assert.Equal(Uri.UriSchemeHttps, uri.Scheme);
            if (uri.Host == GdtEtaxPortal.PublicServicesHost) return Services(uri, csrf);
            Assert.Equal(GdtEtaxPortal.EtaxHost, uri.Host);
            if (Expired) return Html(TimeoutPage);
            if (uri.AbsolutePath == "/etaxnnt/") return Redirect("/etaxnnt/EstablishSession?&fromOpName=corpJumpProc&toOpName=ssoTTHC");
            if (uri.AbsolutePath == "/etaxnnt/EstablishSession") return Html(JumpPage);
            Assert.Equal("/etaxnnt/Request", uri.AbsolutePath);
            var query = System.Web.HttpUtility.ParseQueryString(uri.Query);
            string Value(string name) => form.GetValueOrDefault(name) ?? query[name] ?? "";
            return (Value("dse_operationName"), Value("dse_nextEventName")) switch
            {
                ("corpJumpProc", "start") => Html(AutoSubmit("corpUserLoginProc", "startSSO_TTHC", 2)),
                ("corpUserLoginProc", "startSSO_TTHC") => Html(PluginCheckPage),
                ("corporateHomeProc", "startTTHC") => Html(AutoSubmit("retailIndexProc", "start", 4, "traCuuToKhaiProc")),
                ("traCuuToKhaiProc", "start") => Html(SearchPage(5)),
                ("traCuuToKhaiProc", "query") => Query(Value("ma_gd"), query["pn"]),
                // Như cổng thật: chỉ tải được tệp của dòng thuộc kết quả đang hiển thị, ngoài ra trả "Không tìm thấy tệp".
                ("traCuuToKhaiProc", "downTkhai" or "downBke" or "viewTBao") when !shown.Contains(query["messageId"] ?? query["ctMaGDich"] ?? "") => Html(MissingFilePage(8)),
                ("traCuuToKhaiProc", "downTkhai") when query["messageId"] == "11220260000000001" => File("ETAX11220260000000001.xml", ReturnXml(TaxCode)),
                ("traCuuToKhaiProc", "downTkhai") => Html(MissingFilePage(8)),
                ("traCuuToKhaiProc", "downBke") => File("ETAX11220260000000002.xls", "binary-xls"),
                ("traCuuToKhaiProc", "viewTBao") => Html(NoticePage(9, ("11200000000000001", "0001/2026/TB-TĐT", "V/v: Tiếp nhận hồ sơ thuế điện tử", "06/10/2026 10:29:10"), ("11200000000000002", "0002/2026/TB-TĐT", "V/v: Xác nhận nộp hồ sơ thuế điện tử", "06/10/2026 16:00:00"))),
                ("traCuuToKhaiProc", "download") => File("ETAX" + form["messageId"] + ".xml", NoticeXml(TaxCode)),
                var other => throw new InvalidOperationException("Request ngoài luồng đã kiểm tra: " + other)
            };
        }
        private readonly HashSet<string> shown = [];
        private static readonly string First = Row(1, "11220260000000001", "01/GTGT-TỜ KHAI THUẾ GIÁ TRỊ GIA TĂNG (TT80/2021)", "Q3/2026", "Chính thức", 1, 0, "06/10/2026 10:29:02", "Cơ quan thuế chấp nhận hồ sơ khai thuế điện tử của NNT")
            + AttachmentRow("1.1", "11220260000000002", "PL-Phụ lục kiểm thử", "06/10/2026 10:30:00");
        private static readonly string NoFile = Row(2, "11220260000000009", "05/QTT-TNCN-TỜ KHAI QUYẾT TOÁN THUẾ THU NHẬP CÁ NHÂN (TT80/2021)", "2025", "Chính thức", 1, 0, "22/03/2026 15:59:57", "Cơ quan thuế chấp nhận hồ sơ khai thuế điện tử của NNT", hasFile: false);
        private static readonly string Third = Row(3, "11320260000000003", "04/TNDN-TỜ KHAI THUẾ THU NHẬP DOANH NGHIỆP", "2025", "Chính thức", 1, 0, "22/03/2026 15:51:47", "Cơ quan thuế chấp nhận hồ sơ khai thuế điện tử của NNT");
        private HttpResponseMessage Query(string transactionId, string? page)
        {
            shown.Clear();
            var (html, ids) = (transactionId, page) switch
            {
                _ when Empty => (SearchPage(6, empty: true), Array.Empty<string>()),
                ("11220260000000001", _) => (SearchPage(6, First, 1, 1, 1), ["11220260000000001", "11220260000000002"]),
                ("11220260000000009", _) => (SearchPage(6, NoFile, 1, 1, 1), ["11220260000000009"]),
                ("", "2") => (SearchPage(7, Third, 2, 2, 3), ["11320260000000003"]),
                ("", _) => (SearchPage(6, First + NoFile, 1, 2, 3), new[] { "11220260000000001", "11220260000000002", "11220260000000009" }),
                _ => (SearchPage(6, empty: true), [])
            };
            foreach (var id in ids) shown.Add(id);
            return Html(html);
        }
        private HttpResponseMessage Services(Uri uri, string? csrf) => uri.AbsolutePath switch
        {
            "/tthc/login" => Html(LoginPage("csrf-before-login")),
            "/tthc/login/getCaptcha" => new(HttpStatusCode.OK) { Content = new ByteArrayContent(Png) { Headers = { ContentType = new("image/png") } } },
            "/tthc/loginLDAP" => Json(LoginBody),
            "/tthc/home" => Html(HomePage("csrf-after-login")),
            "/tthc/sso/redirect-to-service" when uri.Query == "?module=360103" && csrf == "csrf-after-login" => new(HttpStatusCode.OK) { Content = new StringContent(SsoTarget) },
            "/tthc/logout" => new(HttpStatusCode.OK),
            _ => new(HttpStatusCode.Forbidden)
        };
        private static HttpResponseMessage Html(string html) => new(HttpStatusCode.OK) { Content = new StringContent(html, Encoding.UTF8, "text/html") };
        private static HttpResponseMessage Json(string json) => new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        private static HttpResponseMessage Redirect(string location) => new(HttpStatusCode.Found) { Headers = { Location = new Uri(location, UriKind.Relative) } };
        private static HttpResponseMessage File(string name, string body)
        {
            var content = new ByteArrayContent(Encoding.UTF8.GetBytes(body));
            content.Headers.ContentType = new("application/octet-stream");
            content.Headers.ContentDisposition = new("attachment") { FileName = name };
            return new(HttpStatusCode.OK) { Content = content };
        }
    }
}
