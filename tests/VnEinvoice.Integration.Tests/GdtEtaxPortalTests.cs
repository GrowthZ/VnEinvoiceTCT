using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using VnEinvoice.Core.Networking;
using VnEinvoice.Infrastructure;
using Xunit;
using static VnEinvoice.Integration.Tests.DvcFixtures;

namespace VnEinvoice.Integration.Tests;

[Trait("Category", "Integration")]
public sealed class GdtEtaxPortalTests
{
    private const string Password = "mật-khẩu tổng hợp";
    private static readonly DateOnly From = new(2026, 10, 1), To = new(2026, 10, 31);

    private static async Task<GdtEtaxPortal> LoggedIn(DvcPortalHandler portal)
    {
        var client = new GdtEtaxPortal(_ => portal, TimeSpan.Zero);
        await client.GetCaptchaAsync(default);
        await client.LoginAsync(" 0100000001-QL ", Password, " abc12 ", default);
        return client;
    }

    [Fact]
    public async Task LoginSearchAndDownload_FollowsVerifiedPortalFlow()
    {
        var portal = new DvcPortalHandler();
        using var client = new GdtEtaxPortal(_ => portal, TimeSpan.Zero);

        Assert.Equal(DvcPortalHandler.Png, await client.GetCaptchaAsync(default));
        await client.LoginAsync(" 0100000001-QL ", Password, " abc12 ", default);

        Assert.True(client.IsReady);
        Assert.Equal((TaxCode, "CÔNG TY KIỂM THỬ & DỊCH VỤ"), (client.TaxCode, client.CompanyName));
        var login = Assert.Single(portal.Requests, r => r.Path == "/tthc/loginLDAP");
        Assert.Equal("csrf-before-login", login.Csrf);
        Assert.Equal("0100000001-QL", login.Form["tenDN"]);
        Assert.Equal(Password, Encoding.UTF8.GetString(Convert.FromBase64String(login.Form["matKhau"]))); // btoa(UTF-8) như frontend
        Assert.Equal(("DN", "abc12"), (login.Form["doiTuong"], login.Form["captcha"]));
        Assert.All(portal.Requests, r => Assert.Equal(GdtEtaxPortal.PublicServicesHost, r.Host));

        Assert.Equal(DvcPortalHandler.Png, await client.GetSearchCaptchaAsync(default));
        Assert.EndsWith("/tthc/getCaptcha", portal.Requests.Last().Path);
        var first = await client.SearchAsync(From, To, " right ", default);
        var query = portal.Requests.Last();
        Assert.Equal("/tthc/ho-so/search", query.Path);
        Assert.Equal("?maNghiepVu=&maTTHC=&maToKhai=&maHoSo=&tuNgay=01%2F10%2F2026&denNgay=31%2F10%2F2026&scope_tdt1=SELF&mstUyQuyen_tdt1=&captcha=right", query.Query);
        Assert.True(query.Htmx);
        Assert.Equal((1, 2, 3), (first.Page, first.TotalPages, first.TotalRecords));
        Assert.Equal([ReturnId, ExtensionId], first.Items.Select(i => i.TransactionId));
        // Trang 2 như nút phân trang của web: gửi lại form (ô mã xác nhận đã bị làm mới nên rỗng) kèm page/size.
        var second = await client.SearchPageAsync(From, To, 2, default);
        Assert.EndsWith("&captcha=&page=2&size=10", portal.Requests.Last().Query);
        Assert.Equal(LaterId, Assert.Single(second.Items).TransactionId);

        // Hồ sơ ở trang 1 trong khi trang 2 đang hiển thị: cổng từ chối validateIdTkhai, client mở lại trang 1 (như bấm số trang) rồi kiểm tra lại.
        var file = await client.DownloadDossierAsync(ReturnId, default);
        Assert.Equal(".zip", file!.Extension);
        Assert.Equal(DossierZip(ReturnId), file.Content);
        Assert.Equal(["/tthc/tchs/files/detail/" + ReturnId, "/tthc/tchs/validateIdTkhai", "/tthc/ho-so/search", "/tthc/tchs/validateIdTkhai", "/tthc/tchs/downloadhoso"],
            portal.Requests.TakeLast(5).Select(r => r.Path));
        Assert.EndsWith("&captcha=&page=1&size=10", portal.Requests[^3].Query);
        // Như frontend: POST JSON kèm CSRF của trang chi tiết.
        var download = portal.Requests.Last();
        Assert.Equal(("csrf-detail-" + ReturnId, $$"""{"maHoSo":"{{ReturnId}}"}"""), (download.Csrf, download.Body));
        Assert.NotNull(await client.DownloadDossierAsync(ReturnId, default));
        Assert.Equal("/tthc/tchs/validateIdTkhai", portal.Requests[^2].Path); // trang 1 đang hiển thị: không mở lại

        var notices = await client.NoticesAsync(ReturnId, default);
        Assert.Equal(["10820260000000001", "10820260000000002"], notices.Select(n => n.Id));
        var requests = portal.Requests.Count;
        var notice = await client.DownloadNoticeAsync(ReturnId, "10820260000000002", default);
        Assert.Equal(".xml", notice!.Extension);
        Assert.Contains("<maNNhan>" + TaxCode, Encoding.UTF8.GetString(notice.Content));
        Assert.Equal(requests + 1, portal.Requests.Count); // trang chi tiết đang mở: không mở lại
        Assert.Equal($$"""{"idTbao":"10820260000000002","loaiTBao":""}""", portal.Requests.Last().Body);
        await Assert.ThrowsAsync<InvalidDataException>(() => client.DownloadNoticeAsync(ReturnId, "10820260000000077", default));
        await Assert.ThrowsAsync<InvalidDataException>(() => client.DownloadNoticeAsync(ReturnId, "1&x=2", default));
        await Assert.ThrowsAsync<InvalidDataException>(() => client.DownloadDossierAsync("../x", default));
        Assert.Null(await client.DownloadDossierAsync(ExtensionId, default)); // cổng trả JSON không có nội dung

        await client.LogoutAsync();
        Assert.Equal("csrf-detail-" + ExtensionId, Assert.Single(portal.Requests, r => r.Path == "/tthc/logout").Csrf);
        Assert.False(client.IsReady);
    }

    [Fact]
    public async Task Search_RequiresUserCaptchaAndMonthRange_AndPagingOnlyAfterCaptchaSearch()
    {
        var portal = new DvcPortalHandler();
        using var client = await LoggedIn(portal);

        await Assert.ThrowsAsync<InvalidDataException>(() => client.SearchAsync(From, To, " ", default));
        await Assert.ThrowsAsync<InvalidDataException>(() => client.SearchAsync(new(2026, 10, 1), new(2026, 11, 1), "right", default)); // 31 ngày > 30
        await Assert.ThrowsAsync<InvalidDataException>(() => client.SearchAsync(To, From, "right", default));
        // Không có lượt tra cứu kèm mã xác nhận của đúng khoảng ngày: không gọi trang sau (không lách CAPTCHA).
        await Assert.ThrowsAsync<InvalidDataException>(() => client.SearchPageAsync(From, To, 2, default));
        Assert.DoesNotContain(portal.Requests, r => r.Path == "/tthc/ho-so/search");

        var wrong = await Assert.ThrowsAsync<InvalidDataException>(() => client.SearchAsync(From, To, "wrong", default));
        Assert.Contains("Mã xác nhận", wrong.Message);
        await Assert.ThrowsAsync<InvalidDataException>(() => client.SearchPageAsync(From, To, 2, default));

        await client.SearchAsync(From, To, "right", default);
        await Assert.ThrowsAsync<InvalidDataException>(() => client.SearchPageAsync(new(2026, 9, 1), new(2026, 9, 30), 2, default));
        Assert.DoesNotContain(portal.Requests, r => r.Path == "/tthc/ho-so/search" && r.Query.Contains("page="));
    }

    [Fact]
    public async Task Download_DossierOutsideLatestSearch_IsRefusedWithExplanation()
    {
        var portal = new DvcPortalHandler();
        using var client = await LoggedIn(portal);
        await client.SearchAsync(From, To, "right", default);

        var error = await Assert.ThrowsAsync<InvalidDataException>(() => client.DownloadDossierAsync(LaterId, default)); // ở trang 2, chưa mở
        Assert.Contains("lượt tra cứu gần nhất", error.Message);
        Assert.DoesNotContain(portal.Requests, r => r.Path == "/tthc/tchs/downloadhoso");
    }

    [Fact]
    public async Task EtaxKindDossier_IsNotDownloadedThroughDvcEndpoint()
    {
        var portal = new DvcPortalHandler { EtaxKind = true };
        using var client = await LoggedIn(portal);
        await client.SearchAsync(From, To, "right", default);

        await Assert.ThrowsAsync<InvalidDataException>(() => client.DownloadDossierAsync(ReturnId, default));
        Assert.DoesNotContain(portal.Requests, r => r.Path == "/tthc/tchs/downloadhoso");
    }

    [Fact]
    public async Task Login_WrongCaptcha_SendsOnePostAndExplainsCaptcha()
    {
        var portal = new DvcPortalHandler { LoginBody = """{"status":"999","desc":"Mã captcha không đúng, vui lòng thử lại."}""" };
        using var client = new GdtEtaxPortal(_ => portal, TimeSpan.Zero);
        await client.GetCaptchaAsync(default);

        var error = await Assert.ThrowsAsync<InvalidDataException>(() => client.LoginAsync("0100000001-QL", Password, "wrong", default));

        Assert.Contains("CAPTCHA", error.Message);
        Assert.DoesNotContain(Password, error.Message);
        Assert.Single(portal.Requests, r => r.Path == "/tthc/loginLDAP");
        Assert.False(client.IsReady);
        await Assert.ThrowsAsync<AuthenticationRequiredException>(() => client.SearchAsync(From, To, "right", default));
        await Assert.ThrowsAsync<AuthenticationRequiredException>(() => client.GetSearchCaptchaAsync(default));
    }

    [Fact]
    public async Task Login_OtherPortalMessage_IsShownWithoutEchoingPassword()
    {
        var portal = new DvcPortalHandler { LoginBody = $$"""{"status":"999","desc":"Sai {{Password}}"}""" };
        using var client = new GdtEtaxPortal(_ => portal, TimeSpan.Zero);
        await client.GetCaptchaAsync(default);

        var error = await Assert.ThrowsAsync<InvalidDataException>(() => client.LoginAsync("0100000001-QL", Password, "abc12", default));

        Assert.DoesNotContain(Password, error.Message);
        Assert.Contains("không rõ lý do", error.Message);
    }

    [Fact]
    public async Task ExpiredSession_RequiresLoginAgain()
    {
        var portal = new DvcPortalHandler();
        using var client = await LoggedIn(portal);
        portal.Expired = true;

        await Assert.ThrowsAsync<AuthenticationRequiredException>(() => client.SearchAsync(From, To, "right", default));
        Assert.False(client.IsReady);
        await Assert.ThrowsAsync<AuthenticationRequiredException>(() => client.DownloadDossierAsync(ReturnId, default));
    }

    [Fact]
    public async Task EmptySearch_ReturnsNoRows()
    {
        var portal = new DvcPortalHandler { Empty = true };
        using var client = await LoggedIn(portal);

        var page = await client.SearchAsync(From, To, "right", default);

        Assert.Empty(page.Items);
        Assert.Equal((0, 0), (page.TotalPages, page.TotalRecords));
    }

    [Fact]
    public async Task LoginPortalAdapter_ReturnsPngCaptchaAndProfile_AndKeepsSessionOnlyWhenPreserved()
    {
        var accountId = Guid.NewGuid();
        using var sessions = new EtaxSessions(_ => new DvcPortalHandler());
        using (var login = new GdtEtaxLoginPortal(sessions))
        {
            var captcha = await login.GetCaptchaAsync(default);
            Assert.Equal(DvcPortalHandler.Png, captcha.Png);
            var profile = await login.LoginAsync("0100000001-QL", Password, captcha.Key, "abc12", default);
            Assert.Equal(TaxCode, profile.TaxCode);
            login.PreserveSession(accountId);
        }
        Assert.NotNull(sessions.Get(accountId));
        sessions.Remove(accountId);
        Assert.Null(sessions.Get(accountId));
    }

    internal sealed record Recorded(string Method, string Host, string Path, string Query, string? Csrf, bool Htmx, string Body, Dictionary<string, string> Form);

    /// <summary>Giả lập dichvucong theo luồng đã quan sát 28/11/2026; trả trang tổng hợp, không gọi mạng.</summary>
    internal sealed class DvcPortalHandler : HttpMessageHandler
    {
        public static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3];
        public List<Recorded> Requests { get; } = [];
        public string LoginBody { get; set; } = """{"status":"200"}""";
        public bool Expired { get; set; }
        public bool Empty { get; set; }
        public bool EtaxKind { get; set; }
        // Như cổng thật: validateIdTkhai chỉ nhận mã hồ sơ thuộc kết quả tra cứu gần nhất.
        private readonly HashSet<string> shown = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var uri = request.RequestUri!;
            var body = request.Content == null ? "" : await request.Content.ReadAsStringAsync(ct);
            var form = request.Content is FormUrlEncodedContent
                ? body.Split('&', StringSplitOptions.RemoveEmptyEntries).Select(p => p.Split('=', 2)).ToDictionary(p => WebUtility.UrlDecode(p[0]), p => WebUtility.UrlDecode(p[1]))
                : [];
            var csrf = request.Headers.TryGetValues("X-XSRF-TOKEN", out var values) ? values.Single() : null;
            Requests.Add(new(request.Method.Method, uri.Host, uri.AbsolutePath, uri.Query, csrf, request.Headers.Contains("HX-Request"), body, form));
            Assert.Equal(Uri.UriSchemeHttps, uri.Scheme);
            Assert.Equal(GdtEtaxPortal.PublicServicesHost, uri.Host);
            var query = System.Web.HttpUtility.ParseQueryString(uri.Query);
            var loggedIn = Requests.Any(r => r.Path == "/tthc/home");
            if (Expired && loggedIn) return new(HttpStatusCode.Forbidden) { Content = new ByteArrayContent([]) };
            switch (uri.AbsolutePath)
            {
                case "/tthc/login": return Html(LoginPage("csrf-before-login"));
                case "/tthc/login/getCaptcha" or "/tthc/getCaptcha": return Image();
                case "/tthc/loginLDAP": return Json(LoginBody);
                case "/tthc/home": return Html(HomePage("csrf-after-login"));
                case "/tthc/logout": return Json("{}");
                case "/tthc/ho-so/search": return Search(query["captcha"] ?? "", query["page"]);
                case "/tthc/tchs/validateIdTkhai": return Text(shown.Contains(query["idTKhai"] ?? "") ? "200" : "400");
                case "/tthc/tchs/downloadhoso":
                {
                    var id = JsonDocument.Parse(body).RootElement.GetProperty("maHoSo").GetString()!;
                    Assert.Equal("csrf-detail-" + id, csrf);
                    return Json(id == ReturnId ? FileJson($"files_{id}.zip", "application/zip", DossierZip(id)) : """{"fileName":null,"fileType":null,"content":null}""");
                }
                case "/tthc/tchs/downloadthongbao":
                {
                    var id = JsonDocument.Parse(body).RootElement.GetProperty("idTbao").GetString()!;
                    return Json(FileJson($"Thong bao_{id}.xml", "xml", Encoding.UTF8.GetBytes(NoticeXml(TaxCode))));
                }
            }
            if (uri.AbsolutePath.StartsWith("/tthc/tchs/files/detail/", StringComparison.Ordinal))
            {
                var id = Uri.UnescapeDataString(uri.AbsolutePath["/tthc/tchs/files/detail/".Length..]);
                return Html(DetailPage("csrf-detail-" + id, id, EtaxKind,
                    ("10820260000000001", "V/v: Tiếp nhận hồ sơ thuế điện tử TT19", "13:35 12/10/2026"),
                    ("10820260000000002", "V/v: Xác nhận nộp hồ sơ thuế điện tử TT19", "03:01 13/10/2026")));
            }
            throw new InvalidOperationException("Request ngoài luồng đã kiểm tra: " + uri);
        }

        private HttpResponseMessage Search(string captcha, string? page)
        {
            if (page == null && captcha != "right") return new(HttpStatusCode.BadRequest) { Content = new StringContent("Mã captcha không chính xác, vui lòng thử lại!", Encoding.UTF8, "text/plain") };
            shown.Clear();
            if (Empty) return Html(EmptyResult);
            if (page == "2") { shown.Add(LaterId); return Html(SearchResult(2, 2, 3, LaterRow)); }
            shown.Add(ReturnId); shown.Add(ExtensionId);
            return Html(SearchResult(1, 2, 3, ReturnRow + ExtensionRow));
        }

        private static HttpResponseMessage Html(string html) => new(HttpStatusCode.OK) { Content = new StringContent(html, Encoding.UTF8, "text/html") };
        private static HttpResponseMessage Text(string text) => new(HttpStatusCode.OK) { Content = new StringContent(text, Encoding.UTF8, "text/plain") };
        private static HttpResponseMessage Json(string json) => new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        private static HttpResponseMessage Image()
        {
            var content = new ByteArrayContent(Png);
            content.Headers.ContentType = new MediaTypeHeaderValue("image/png");
            return new(HttpStatusCode.OK) { Content = content };
        }
    }
}
