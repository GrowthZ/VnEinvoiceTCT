using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Web;
using VnEinvoice.Core.Abstractions;
using VnEinvoice.Core.Models;
using VnEinvoice.Core.Networking;
using VnEinvoice.Infrastructure;
using Xunit;

namespace VnEinvoice.Integration.Tests;

[Trait("Category", "Integration")]
public sealed class GdtInvoicePortalAdapterTests
{
    [Fact]
    public async Task SearchAsync_Purchase_ElectronicByMonth_CashRegisterByTenDays_WithCaptchaPerRequest()
    {
        var handler = new SearchHandler();
        using var runtime = new GdtPortalRuntime(new() { PortalMinimumIntervalMs = 0 }, _ => handler);
        var accountId = Guid.NewGuid();
        runtime.Sessions.Establish(new(accountId, TaxPortalKind.EInvoice), "synthetic-token");

        var pages = new List<int>(); var loaded = 0; var planned = (Parts: 0, Captcha: 0); var prompts = new List<SearchCaptchaRequest>();
        var found = await new GdtInvoicePortalAdapter(runtime).SearchAsync(accountId, new(2026, 6, 15), new(2026, 7, 10), InvoiceDirection.Incoming, default,
            new SyncProgress<InvoiceSearchProgress>(p => { lock (pages) { if (p.PartLoaded) loaded++; if (p.Found.Count > 0) pages.Add(p.Found.Count); if (p.PlannedParts > 0) planned = (p.PlannedParts, p.CaptchaParts); } }),
            captcha: Solver(prompts));
        var invoices = found.Invoices;

        // HĐ điện tử theo tháng, không lọc ttxly, cộng 1 trang tiếp theo; HĐ máy tính tiền theo kỳ 10 ngày liền nhau: 15–24/06, 25/06–04/07, 05–10/07.
        Assert.Equal(["tdlap=ge=01/07/2026T00:00:00;tdlap=le=10/07/2026T23:59:59", "tdlap=ge=15/06/2026T00:00:00;tdlap=le=30/06/2026T23:59:59"],
            handler.Requests.Where(r => r.Path.StartsWith("/api/query/")).Select(r => r.Search).Distinct().Order(StringComparer.Ordinal));
        Assert.Equal(3, handler.Requests.Count(r => r.Path == "/api/query/invoices/purchase"));
        Assert.Equal(["tdlap=ge=05/07/2026T00:00:00;tdlap=le=10/07/2026T23:59:59", "tdlap=ge=15/06/2026T00:00:00;tdlap=le=24/06/2026T23:59:59", "tdlap=ge=25/06/2026T00:00:00;tdlap=le=04/07/2026T23:59:59"],
            handler.Requests.Where(r => r.Path.StartsWith("/api/sco-query/")).Select(r => r.Search).Order(StringComparer.Ordinal));
        // Mỗi request HĐ máy tính tiền một CAPTCHA mới; mã gửi cả query string lẫn header như frontend; HĐ điện tử không cần mã.
        Assert.Equal((3, 3), (handler.CaptchaRequests, prompts.Count));
        Assert.All(handler.Requests.Where(r => r.Path.StartsWith("/api/sco-query/")), r => Assert.Matches("^key-[0-9]+=abc123$", r.Captcha));
        Assert.Equal(3, handler.Requests.Where(r => r.Path.StartsWith("/api/sco-query/")).Select(r => r.Captcha).Distinct().Count());
        Assert.All(handler.Requests.Where(r => r.Path.StartsWith("/api/query/")), r => Assert.Null(r.Captcha));
        Assert.Equal((5, 3), planned);
        Assert.Contains("05/07–10/07/2026", prompts[0].Purpose); // mới nhất trước
        Assert.Equal(3, prompts[0].Remaining);
        // Các phần chạy song song nhưng không quá PortalConcurrency (mặc định 2); hóa đơn báo ngay từng trang, mỗi phần báo một lần tải xong.
        Assert.Equal(2, handler.MaxInFlight);
        Assert.Equal([2, 1], pages);
        Assert.Equal(5, loaded);
        Assert.Empty(found.Skipped);
        // Header như trang tra cứu; thiếu chúng cổng xử lý chậm hơn ~10 lần.
        Assert.Equal("Tìm kiếm (hóa đơn mua vào)", handler.Requests.First(r => r.Path == "/api/query/invoices/purchase").Action);
        Assert.Equal("Tìm kiếm (hóa đơn máy tính tiền mua vào)", handler.Requests.First(r => r.Path == "/api/sco-query/invoices/purchase").Action);

        Assert.Equal(3, invoices.Count);
        Assert.Equal(["1", "3"], invoices.Where(i => i.HasXml).Select(i => i.InvoiceNumber)); // hsgoc null = không có XML
        var cancelled = Assert.Single(invoices, i => i.InvoiceNumber == "3");
        Assert.Equal(new DateTime(2026, 7, 1), cancelled.IssueDate); // 30/06 17:00 UTC = 01/07 giờ Việt Nam
        Assert.Equal(("0100000009", "Synthetic seller", "Synthetic buyer"), (cancelled.SellerTaxCode, cancelled.SellerName, cancelled.BuyerName));
        Assert.Equal((1000m, 80m, 1080m), (cancelled.SubTotal, cancelled.TaxAmount, cancelled.TotalAmount));
        Assert.Equal((InvoiceLifecycleStatus.Cancelled, "Hóa đơn đã bị hủy", "Đã cấp mã hóa đơn", 5m), (cancelled.Status, cancelled.StatusText, cancelled.ProcessingText, cancelled.FeeAmount));
        var original = Assert.Single(invoices, i => i.Original != null).Original!;
        Assert.Equal(("1", "C26TAA", "1", new DateTime(2026, 6, 30), "Hóa đơn đã bị điều chỉnh"), (original.InvoiceTemplate, original.InvoiceSymbol, original.InvoiceNumber, original.IssueDate, original.StatusText));
        Assert.Equal("Sai đơn giá", invoices.Single(i => i.Original != null).OriginalNote);
    }

    [Theory]
    [InlineData(HttpStatusCode.GatewayTimeout)]
    [InlineData(HttpStatusCode.TooManyRequests)] // sco-query lấy nhiều mẫu nên dễ bị giới hạn tần suất hơn
    public async Task SearchAsync_CashRegisterDown_KeepsElectronicInvoices_AndReportsSkippedMonth(HttpStatusCode status)
    {
        var handler = new SearchHandler { CashRegisterDown = status };
        using var runtime = new GdtPortalRuntime(new() { PortalMinimumIntervalMs = 0 }, _ => handler);
        var accountId = Guid.NewGuid();
        runtime.Sessions.Establish(new(accountId, TaxPortalKind.EInvoice), "synthetic-token");
        var adapter = new GdtInvoicePortalAdapter(runtime);

        var found = await adapter.SearchAsync(accountId, new(2026, 7, 1), new(2026, 7, 10), InvoiceDirection.Incoming, default, captcha: Solver([]));

        Assert.Equal(3, found.Invoices.Count);
        Assert.Equal(["01/07–10/07/2026 (HĐ máy tính tiền)"], found.Skipped);
        Assert.Equal(3, handler.Requests.Count(r => r.Path.StartsWith("/api/sco-query/"))); // 1 lần + 2 retry (cùng mã) rồi bỏ qua kỳ
        Assert.Equal(1, handler.CaptchaRequests);

        handler.Requests.Clear();
        var electronic = await adapter.SearchAsync(accountId, new(2026, 7, 1), new(2026, 7, 10), InvoiceDirection.Incoming, default, origins: [GdtInvoicePortalAdapter.Electronic]);

        Assert.Equal((3, 0), (electronic.Invoices.Count, electronic.Skipped.Count));
        Assert.DoesNotContain(handler.Requests, r => r.Path.StartsWith("/api/sco-query/"));
    }

    [Fact]
    public async Task SearchAsync_CashRegister_EachPageNeedsCaptcha_WrongCaptchaAsksAgain_WithoutDroppingSession()
    {
        var handler = new SearchHandler { CashRegisterPaged = true };
        using var runtime = new GdtPortalRuntime(new() { PortalMinimumIntervalMs = 0 }, _ => handler);
        var accountId = Guid.NewGuid();
        runtime.Sessions.Establish(new(accountId, TaxPortalKind.EInvoice), "synthetic-token");
        var prompts = new List<SearchCaptchaRequest>();

        var found = await new GdtInvoicePortalAdapter(runtime).SearchAsync(accountId, new(2026, 7, 1), new(2026, 7, 10), InvoiceDirection.Incoming, default,
            origins: [GdtInvoicePortalAdapter.CashRegister], captcha: Solver(prompts, firstAnswer: "wrong"));

        Assert.Equal(3, found.Invoices.Count);
        Assert.Empty(found.Skipped);
        // Trang 1 sai mã (401 "Mã captcha không đúng.") → hỏi mã mới cho đúng trang đó; trang 2 cũng cần mã riêng.
        Assert.Equal([null, "Cổng Thuế báo mã CAPTCHA chưa đúng hoặc đã hết hạn. Nhập mã trong ảnh mới.", null], prompts.Select(p => p.Error));
        Assert.Equal(["trang 1", "trang 1", "trang 2"], prompts.Select(p => p.Purpose[^7..]));
        Assert.Equal([null, null, "c1"], handler.Requests.Select(r => r.State));
        // 401 do sai CAPTCHA không phải phiên hết hạn: không bắt đăng nhập lại.
        Assert.Equal(SessionState.Authenticated, runtime.Sessions.Get(new(accountId, TaxPortalKind.EInvoice)).State);
    }

    [Fact]
    public async Task SearchAsync_CashRegister_DeclinedOrNoSolver_ReportsMissingWindows_KeepsElectronic()
    {
        var handler = new SearchHandler();
        using var runtime = new GdtPortalRuntime(new() { PortalMinimumIntervalMs = 0 }, _ => handler);
        var accountId = Guid.NewGuid();
        runtime.Sessions.Establish(new(accountId, TaxPortalKind.EInvoice), "synthetic-token");
        var adapter = new GdtInvoicePortalAdapter(runtime); var asked = 0;

        var declined = await adapter.SearchAsync(accountId, new(2026, 7, 1), new(2026, 7, 31), InvoiceDirection.Incoming, default,
            captcha: (_, _) => { Interlocked.Increment(ref asked); return Task.FromResult<SearchCaptchaAnswer?>(null); });

        Assert.Equal(3, declined.Invoices.Count);
        // Bỏ qua một lần là bỏ cả các kỳ còn lại của lượt (kỳ đã chờ sẵn trong pipeline cũng không hỏi lại).
        Assert.Equal(1, asked);
        Assert.Equal(["01/07–10/07/2026 (HĐ máy tính tiền, chưa nhập CAPTCHA)", "11/07–20/07/2026 (HĐ máy tính tiền, chưa nhập CAPTCHA)",
            "21/07–30/07/2026 (HĐ máy tính tiền, chưa nhập CAPTCHA)", "31/07–31/07/2026 (HĐ máy tính tiền, chưa nhập CAPTCHA)"], declined.Skipped);
        Assert.DoesNotContain(handler.Requests, r => r.Path.StartsWith("/api/sco-query/"));

        var noSolver = await adapter.SearchAsync(accountId, new(2026, 7, 1), new(2026, 7, 10), InvoiceDirection.Incoming, default);
        Assert.Equal(["01/07–10/07/2026 (HĐ máy tính tiền, chưa nhập CAPTCHA)"], noSolver.Skipped);
        Assert.Equal(0, handler.CaptchaRequests);
    }

    [Fact]
    public async Task SearchAsync_CashRegister_ReusesCompletedPastWindows_WithoutNewCaptcha()
    {
        var handler = new SearchHandler { CashRegisterPaged = true };
        using var runtime = new GdtPortalRuntime(new() { PortalMinimumIntervalMs = 0 }, _ => handler);
        var accountId = Guid.NewGuid();
        runtime.Sessions.Establish(new(accountId, TaxPortalKind.EInvoice), "synthetic-token");
        var adapter = new GdtInvoicePortalAdapter(runtime); var prompts = new List<SearchCaptchaRequest>();
        string[] cashRegister = [GdtInvoicePortalAdapter.CashRegister];

        var first = await adapter.SearchAsync(accountId, new(2026, 7, 1), new(2026, 7, 10), InvoiceDirection.Incoming, default, origins: cashRegister, captcha: Solver(prompts));
        Assert.Equal((3, 2), (first.Invoices.Count, prompts.Count));

        // Mở rộng kỳ: 01–10/07 dùng lại, chỉ 11–20/07 phải tra (1 mã).
        prompts.Clear(); var planned = -1; var reported = 0;
        var wider = await adapter.SearchAsync(accountId, new(2026, 7, 1), new(2026, 7, 20), InvoiceDirection.Incoming, default,
            new SyncProgress<InvoiceSearchProgress>(p => { if (p.PlannedParts > 0) planned = p.CaptchaParts; Interlocked.Add(ref reported, p.Found.Count); }), cashRegister, Solver(prompts));
        Assert.Equal((3, 3, 1), (wider.Invoices.Count, reported, planned));
        Assert.Contains("11/07–20/07/2026", Assert.Single(prompts).Purpose);
        // Chiều bán ra không dùng chung dữ liệu với mua vào.
        await adapter.SearchAsync(accountId, new(2026, 7, 1), new(2026, 7, 10), InvoiceDirection.Outgoing, default, origins: cashRegister, captcha: Solver(prompts));
        Assert.Equal(2, prompts.Count);
    }

    /// <summary>Giả lập người dùng nhập mã cho ảnh vừa lấy; firstAnswer dùng cho lần hỏi đầu (vd mã sai).</summary>
    private static SearchCaptchaSolver Solver(List<SearchCaptchaRequest> prompts, string? firstAnswer = null) => async (request, ct) =>
    {
        bool first; lock (prompts) { first = prompts.Count == 0; prompts.Add(request); }
        var captcha = await request.NewCaptchaAsync(ct);
        Assert.StartsWith("<svg", captcha.Svg);
        return new(captcha.Key, first && firstAnswer != null ? firstAnswer : "abc123");
    };

    [Fact]
    public async Task SearchAsync_WithoutLogin_RequiresHumanVerification()
    {
        var handler = new SearchHandler();
        using var runtime = new GdtPortalRuntime(new() { PortalMinimumIntervalMs = 0 }, _ => handler);

        await Assert.ThrowsAsync<AuthenticationRequiredException>(() =>
            new GdtInvoicePortalAdapter(runtime).SearchAsync(Guid.NewGuid(), new(2026, 7, 1), new(2026, 7, 31), InvoiceDirection.Outgoing, default));
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task DownloadXmlAsync_UnzipsPortalArchive_AndSurfacesPortalErrorMessage()
    {
        var zip = new MemoryStream();
        using (var archive = new System.IO.Compression.ZipArchive(zip, System.IO.Compression.ZipArchiveMode.Create, true))
        {
            using (var writer = new StreamWriter(archive.CreateEntry("details.js").Open())) writer.Write("synthetic");
            using (var writer = new StreamWriter(archive.CreateEntry("invoice.xml").Open())) writer.Write("<HDon>synthetic</HDon>");
        }
        var requests = new List<string>();
        var handler = new DelegateHandler(request =>
        {
            requests.Add(request.RequestUri!.PathAndQuery);
            return request.RequestUri.Query.Contains("shdon=404")
                ? new HttpResponseMessage(HttpStatusCode.BadRequest) { Content = new StringContent("""{"message":"Không tồn tại hồ sơ gốc"}""", Encoding.UTF8, "application/json") }
                : new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(zip.ToArray()) };
        });
        using var runtime = new GdtPortalRuntime(new() { PortalMinimumIntervalMs = 0 }, _ => handler);
        var accountId = Guid.NewGuid();
        runtime.Sessions.Establish(new(accountId, TaxPortalKind.EInvoice), "synthetic-token");
        var adapter = new GdtInvoicePortalAdapter(runtime);
        string Id(string number) => System.Text.Json.JsonSerializer.Serialize(new GdtInvoiceIdentity("query", "id", "0100000009", "1", "C26TAA", number));

        using var xml = await adapter.DownloadXmlAsync(accountId, Id("12"), default);

        Assert.Equal("<HDon>synthetic</HDon>", new StreamReader(xml).ReadToEnd());
        Assert.Equal("/api/query/invoices/export-xml?nbmst=0100000009&khmshdon=1&khhdon=C26TAA&shdon=12", requests[0]);
        var error = await Assert.ThrowsAsync<VnEinvoice.Application.DownloadException>(() => adapter.DownloadXmlAsync(accountId, Id("404"), default));
        Assert.Contains("Không tồn tại hồ sơ gốc", error.Message);
    }

    [Theory]
    // URL người dùng quan sát khi xem hóa đơn trên cổng (dòng tra cứu không có lhdon).
    [InlineData("query", "4601602905", "C26TTP", "401", "", "/api/query/invoices/detail?nbmst=4601602905&khhdon=C26TTP&shdon=401&khmshdon=1")]
    [InlineData("sco-query", "0100000009", "C26MAA", "12", "1", "/api/sco-query/invoices/detail?nbmst=0100000009&lhdon=1&khhdon=C26MAA&shdon=12&khmshdon=1")]
    public async Task GetDetailAsync_SendsPrintParameters_LikePortalViewInvoice(string origin, string seller, string symbol, string number, string kind, string expected)
    {
        var requests = new List<string>();
        var handler = new DelegateHandler(request =>
        {
            requests.Add(request.RequestUri!.PathAndQuery);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"shdon":12,"tgtttbchu":"Synthetic"}""", Encoding.UTF8, "application/json") };
        });
        using var runtime = new GdtPortalRuntime(new() { PortalMinimumIntervalMs = 0 }, _ => handler);
        var accountId = Guid.NewGuid();
        runtime.Sessions.Establish(new(accountId, TaxPortalKind.EInvoice), "synthetic-token");
        var adapter = new GdtInvoicePortalAdapter(runtime);

        using var detail = await adapter.GetDetailAsync(accountId, System.Text.Json.JsonSerializer.Serialize(new GdtInvoiceIdentity(origin, "id", seller, "1", symbol, number, kind)), default);

        Assert.Equal("Synthetic", detail.RootElement.GetProperty("tgtttbchu").GetString());
        Assert.Equal(expected, Assert.Single(requests));
        await Assert.ThrowsAsync<ArgumentException>(() => adapter.GetPrintAssetAsync(accountId, "../secret", default));
    }

    /// <summary>Progress<T> gửi qua thread pool nên không chắc đã chạy khi await xong; bản này gọi ngay.</summary>
    private sealed class SyncProgress<T>(Action<T> report) : IProgress<T>
    {
        public void Report(T value) => report(value);
    }

    private sealed class DelegateHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => Task.FromResult(respond(request));
    }

    private sealed class SearchHandler : HttpMessageHandler
    {
        /// <summary>Captcha: "ckey=cvalue" của request HĐ máy tính tiền (đã kiểm query string khớp header), null nếu không gửi.</summary>
        public List<(string Path, string Search, string? State, string? Action, string? Captcha)> Requests { get; } = [];
        /// <summary>Giả lập sco-query luôn lỗi: 504 như khi treo tới gateway, hoặc 429.</summary>
        public HttpStatusCode? CashRegisterDown { get; init; }
        /// <summary>sco-query mua vào có 2 trang dữ liệu ở kỳ chứa 01/07/2026 (mặc định chỉ HĐ điện tử có dữ liệu).</summary>
        public bool CashRegisterPaged { get; init; }
        public int CaptchaRequests => captchas;
        /// <summary>Số request cùng lúc lớn nhất mà handler thấy (mỗi request giữ 20 ms để các request chồng lên nhau).</summary>
        public int MaxInFlight { get; private set; }
        private int inFlight, captchas;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (request.RequestUri!.AbsolutePath == "/api/captcha")
            {
                Assert.Null(request.Headers.Authorization); // như frontend captchaGet: không gắn token
                var n = Interlocked.Increment(ref captchas);
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent($$"""{"key":"key-{{n}}","content":"<svg xmlns=\"http://www.w3.org/2000/svg\"></svg>"}""", Encoding.UTF8, "application/json") };
            }
            Assert.Equal("synthetic-token", request.Headers.Authorization?.Parameter);
            var query = HttpUtility.ParseQueryString(request.RequestUri.Query);
            var search = query["search"]!; var state = query["state"];
            Assert.Contains("search=tdlap=ge=", request.RequestUri.Query); // không mã hóa URL, như frontend
            Assert.Equal("/tra-cuu/tra-cuu-hoa-don", request.Headers.GetValues("End-Point").Single());
            string? captcha = null;
            if (query["ckey"] is { } key)
            {
                Assert.Equal((key, query["cvalue"]), (request.Headers.GetValues("ckey").Single(), request.Headers.GetValues("cvalue").Single()));
                captcha = key + "=" + query["cvalue"];
            }
            var cashRegister = request.RequestUri.AbsolutePath.StartsWith("/api/sco-query/");
            Assert.Equal(cashRegister, captcha != null);
            lock (Requests)
            {
                MaxInFlight = Math.Max(MaxInFlight, ++inFlight);
                Requests.Add((request.RequestUri.AbsolutePath, search, state, request.Headers.TryGetValues("Action", out var action) ? Uri.UnescapeDataString(action.Single()) : null, captcha));
            }
            try { await Task.Delay(20, ct); }
            finally { lock (Requests) inFlight--; }
            if (CashRegisterDown is { } down && cashRegister) return new HttpResponseMessage(down) { Content = new StringContent("") };
            if (cashRegister && query["cvalue"] != "abc123")
                return new HttpResponseMessage(HttpStatusCode.Unauthorized) { Content = new StringContent("""{"status":401,"message":"Mã captcha không đúng."}""", Encoding.UTF8, "application/json") };
            var paged = search.Contains("01/07/2026") && (request.RequestUri.AbsolutePath == "/api/query/invoices/purchase" || CashRegisterPaged && request.RequestUri.AbsolutePath == "/api/sco-query/invoices/purchase");
            var body = !paged ? """{"datas":[],"total":0,"state":null}"""
                // The last page still returns a cursor: the reported total must end pagination.
                : state == null ? $$"""{"datas":[{{Row(1, 1)}},{{Row(2, 3, "null", Adjusts)}}],"total":3,"state":"c1"}"""
                : $$"""{"datas":[{{Row(3, 6)}}],"total":3,"state":"c2"}""";
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        }
        /// <summary>HĐ điều chỉnh cho C26TAA/1, ngày gốc 30/06 giờ Việt Nam.</summary>
        private const string Adjusts = ""","gchdgoc":"Sai đơn giá","khmshdgoc":1,"khhdgoc":"C26TAA","shdgoc":1,"tdlhdgoc":"2026-06-29T17:00:00Z","tchat":3""";
        private static string Row(int number, int status, string hsgoc = "\"hs-1\"", string extra = "") => $$"""{"id":"id-{{number}}","hsgoc":{{hsgoc}},"nbmst":"0100000009","nbten":"Synthetic seller","nmmst":"0100000001","nmten":"Synthetic buyer","khmshdon":1,"khhdon":"C26TAA","shdon":{{number}},"tdlap":"2026-06-30T17:00:00Z","tgtcthue":1000,"ttcktmai":0,"tgtphi":5,"tgtthue":80,"tgtttbso":1080,"tthai":{{status}},"ttxly":5{{extra}}}""";
    }
}
