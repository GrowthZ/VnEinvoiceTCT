using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using VnEinvoice.Application;
using VnEinvoice.Core.Networking;

namespace VnEinvoice.Infrastructure;

/// <summary>
/// Tra cứu và tải hồ sơ đã nộp của một doanh nghiệp trên dichvucong.gdt.gov.vn (mục "Tra cứu hồ sơ đã nộp trên DVC"):
/// đăng nhập bằng tài khoản Thuế điện tử + CAPTCHA, tra cứu theo ngày nộp (mỗi lượt cần CAPTCHA tra cứu, tối đa 30 ngày),
/// tải hồ sơ (zip tờ khai XML) và thông báo của cơ quan thuế. Luồng và tham số đối chiếu trang thật 28/11/2026,
/// xem docs/API_VERIFICATION.md. Mỗi instance có cookie riêng cho một doanh nghiệp; chỉ giữ trong RAM. Request gửi lần lượt.
/// </summary>
public sealed class GdtEtaxPortal : IDisposable
{
    public const string PublicServicesHost = "dichvucong.gdt.gov.vn";
    private const string ServicesBase = "https://" + PublicServicesHost + "/tthc/";
    private const int MaxFileBytes = 50 * 1024 * 1024;
    private const int MaxPageBytes = 8 * 1024 * 1024;
    private static readonly Dictionary<string, string> Extensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ["application/zip"] = ".zip", ["zip"] = ".zip", ["xml"] = ".xml", ["application/xml"] = ".xml", ["text/xml"] = ".xml", ["pdf"] = ".pdf", ["application/pdf"] = ".pdf"
    };
    private readonly HttpClient http;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly TimeSpan minimumInterval;
    private DateTime lastSentUtc = DateTime.MinValue;
    private string? csrf;
    private bool loggedIn;
    // Khoảng ngày đã tra cứu kèm CAPTCHA hợp lệ: các trang sau của đúng khoảng này đi theo nút phân trang như trên web.
    private (DateOnly From, DateOnly To)? searched;
    // Trang kết quả chứa từng hồ sơ của lượt tra cứu đó và trang đang hiển thị: cổng chỉ xác nhận (validateIdTkhai) hồ sơ của trang đang hiển thị.
    private readonly Dictionary<string, int> resultPages = [];
    private int shownPage;
    // Trang chi tiết hồ sơ đang mở (mã CSRF, danh sách thông báo): tải tờ khai và thông báo của cùng hồ sơ không mở lại trang.
    private (string Id, DvcHtml.Dossier Page)? openDossier;
    private bool disposed;

    public string TaxCode { get; private set; } = "";
    public string CompanyName { get; private set; } = "";
    /// <summary>Đã đăng nhập dichvucong và phiên chưa báo hết hạn.</summary>
    public bool IsReady => loggedIn;

    public GdtEtaxPortal(Func<CookieContainer, HttpMessageHandler>? handlerFactory = null, TimeSpan? minimumInterval = null)
    {
        var cookies = new CookieContainer();
        var handler = handlerFactory?.Invoke(cookies) ?? new HttpClientHandler
        {
            CookieContainer = cookies, UseCookies = true, AllowAutoRedirect = false,
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
        };
        http = new HttpClient(handler, disposeHandler: true) { Timeout = TimeSpan.FromSeconds(90) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/141.0.0.0 Safari/537.36");
        http.DefaultRequestHeaders.AcceptLanguage.ParseAdd("vi-VN, vi;q=0.9, en-US;q=0.8");
        this.minimumInterval = minimumInterval ?? TimeSpan.FromMilliseconds(300);
    }

    /// <summary>Ảnh CAPTCHA PNG của trang đăng nhập. Mỗi lần gọi là mã mới, gắn với cookie phiên này.</summary>
    public Task<byte[]> GetCaptchaAsync(CancellationToken ct) => Locked(async () =>
    {
        if (csrf == null)
        {
            var login = await GetTextAsync(ServicesBase + "login", ct);
            csrf = DvcHtml.MetaCsrf(login) ?? throw new InvalidDataException("Trang đăng nhập dịch vụ công đã thay đổi (không có mã CSRF). Vui lòng đăng nhập trên dichvucong.gdt.gov.vn.");
        }
        return await ImageAsync(ServicesBase + "login/getCaptcha?" + DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), ct);
    }, ct);

    /// <summary>
    /// Đăng nhập "tài khoản Thuế điện tử" đối tượng Doanh nghiệp trên dichvucong. Gửi đúng một POST, không tự thử lại.
    /// Sau khi đăng nhập đọc MST/tên trên trang chủ để đối chiếu doanh nghiệp.
    /// </summary>
    public Task LoginAsync(string username, string password, string captcha, CancellationToken ct) => Locked(async () =>
    {
        if (string.IsNullOrWhiteSpace(username) || string.IsNullOrEmpty(password) || string.IsNullOrWhiteSpace(captcha))
            throw new InvalidDataException("Nhập tài khoản, mật khẩu Thuế điện tử và mã CAPTCHA.");
        if (csrf == null) throw new InvalidDataException("CAPTCHA chưa được tải. Vui lòng lấy mã mới.");
        loggedIn = false; searched = null; openDossier = null; TaxCode = ""; CompanyName = "";
        var body = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            // Như frontend: matKhau = btoa(unescape(encodeURIComponent(matKhau))), tức Base64 của UTF-8.
            ["tenDN"] = username.Trim(), ["matKhau"] = Convert.ToBase64String(Encoding.UTF8.GetBytes(password)),
            ["doiTuong"] = "DN", ["captcha"] = captcha.Trim()
        });
        string json;
        using (var response = await SendAsync(() => Ajax(HttpMethod.Post, ServicesBase + "loginLDAP", body), ct))
        {
            json = Encoding.UTF8.GetString(await ReadBoundedAsync(response, 64 * 1024, ct));
            if (!response.IsSuccessStatusCode) throw new InvalidDataException($"Cổng dịch vụ công từ chối đăng nhập (HTTP {(int)response.StatusCode}). Lấy CAPTCHA mới rồi thử lại sau ít phút.");
        }
        string status, desc;
        try
        {
            using var doc = JsonDocument.Parse(json);
            status = doc.RootElement.TryGetProperty("status", out var s) ? s.ToString() : "";
            desc = doc.RootElement.TryGetProperty("desc", out var d) && d.ValueKind == JsonValueKind.String ? d.GetString()!.Trim() : "";
        }
        catch (JsonException) { throw new InvalidDataException("Phản hồi đăng nhập dịch vụ công không đúng định dạng đã kiểm tra. Vui lòng đăng nhập trên cổng."); }
        // 200: vào trang chủ; 201: trang chủ kèm khảo sát đánh giá. Mã khác là lỗi, desc là thông báo của cổng.
        if (status is not ("200" or "201"))
        {
            if (desc.Contains(password, StringComparison.Ordinal)) desc = "";
            if (desc.Contains("captcha", StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Mã CAPTCHA không đúng. Lấy mã mới và nhập lại đúng chữ trong ảnh.");
            throw new InvalidDataException("Cổng dịch vụ công chưa cho đăng nhập: " + (desc.Length > 0 ? desc : "không rõ lý do") + ". Kiểm tra tài khoản/mật khẩu Thuế điện tử đã lưu.");
        }
        var home = await GetTextAsync(ServicesBase + "home", ct);
        var company = DvcHtml.LoggedInCompany(home)
            ?? throw new InvalidDataException("Đăng nhập thành công nhưng không đọc được MST tổ chức trên trang chủ. Tài khoản có nhiều MST cần chọn MST trên dichvucong.gdt.gov.vn.");
        TaxCode = company.TaxCode; CompanyName = company.Name;
        csrf = DvcHtml.MetaCsrf(home) ?? csrf; // Spring đổi mã CSRF sau khi đăng nhập.
        loggedIn = true;
    }, ct);

    /// <summary>Ảnh CAPTCHA của ô "Mã xác nhận" trên trang Tra cứu hồ sơ. Cổng kiểm tra mã này ở mỗi lượt tìm kiếm.</summary>
    public Task<byte[]> GetSearchCaptchaAsync(CancellationToken ct) => Locked(() =>
    {
        RequireLogin();
        return ImageAsync(ServicesBase + "getCaptcha?" + DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), ct);
    }, ct);

    /// <summary>
    /// Trang 1 của "Tra cứu hồ sơ đã nộp trên DVC" theo ngày nộp, đúng form web (mọi loại thủ tục, tự kê khai). Mã sai: InvalidDataException.
    /// </summary>
    public Task<TaxReturnSearchPage> SearchAsync(DateOnly from, DateOnly to, string captcha, CancellationToken ct) => Locked(async () =>
    {
        RequireLogin();
        if (to < from || to.DayNumber - from.DayNumber > TaxReturnText.MaxSearchDays) throw new InvalidDataException($"Mỗi lần tra cứu hồ sơ tối đa {TaxReturnText.MaxSearchDays} ngày (một tháng).");
        if (string.IsNullOrWhiteSpace(captcha)) throw new InvalidDataException("Nhập mã xác nhận (CAPTCHA) tra cứu.");
        searched = null; openDossier = null; resultPages.Clear();
        var result = Remember(await QueryAsync(SearchQuery(from, to, captcha.Trim()), ct));
        searched = (from, to);
        return result;
    }, ct);

    /// <summary>Trang sau của lượt tra cứu vừa làm (nút phân trang của web gửi lại form với page/size, ô mã xác nhận đã được làm mới nên để trống).</summary>
    public Task<TaxReturnSearchPage> SearchPageAsync(DateOnly from, DateOnly to, int page, CancellationToken ct) => Locked(async () =>
    {
        RequireLogin();
        if (searched != (from, to) || page < 2) throw new InvalidDataException("Chưa tra cứu trang 1 của khoảng ngày này. Vui lòng tra cứu lại.");
        return await ShowPageAsync(page, ct);
    }, ct);

    private async Task<TaxReturnSearchPage> ShowPageAsync(int page, CancellationToken ct)
    {
        var (from, to) = searched ?? throw new InvalidDataException("Chưa tra cứu khoảng ngày này. Vui lòng tra cứu lại.");
        var result = await QueryAsync(SearchQuery(from, to, "") + "&page=" + page.ToString(CultureInfo.InvariantCulture) + "&size=10", ct);
        if (result.Page != page) throw new InvalidDataException("Cổng trả về sai trang kết quả. Vui lòng tra cứu lại.");
        return Remember(result);
    }
    private TaxReturnSearchPage Remember(TaxReturnSearchPage result)
    {
        shownPage = result.Page;
        foreach (var item in result.Items) resultPages[item.TransactionId] = result.Page;
        return result;
    }

    /// <summary>Mở trang chi tiết hồ sơ: danh sách thông báo của cơ quan thuế (thứ tự như trên cổng).</summary>
    public Task<List<TaxNoticeItem>> NoticesAsync(string dossierId, CancellationToken ct) => Locked(async () => (await OpenDossierAsync(dossierId, ct)).Notices, ct);

    /// <summary>Nút "Tải xuống" của hồ sơ: cổng trả zip chứa tờ khai XML (và tài liệu kèm theo). null: cổng không có nội dung tệp.</summary>
    public Task<PortalFile?> DownloadDossierAsync(string dossierId, CancellationToken ct) => Locked(async () =>
    {
        var dossier = await OpenDossierAsync(dossierId, ct);
        if (dossier.FromEtax) throw new InvalidDataException("Hồ sơ này nộp qua Thuế điện tử; cổng dịch vụ công tải theo luồng khác, phần mềm chưa hỗ trợ. Tải trực tiếp trên dichvucong.gdt.gov.vn.");
        // Như frontend: kiểm tra mã hồ sơ rồi mới tải. Cổng chỉ nhận hồ sơ thuộc trang kết quả đang hiển thị; hồ sơ ở trang khác
        // của cùng lượt tra cứu thì mở lại trang đó như người dùng bấm số trang trên web.
        var check = await ValidateAsync(dossierId, ct);
        if (check != "200" && resultPages.TryGetValue(dossierId, out var page) && page != shownPage)
        {
            await ShowPageAsync(page, ct);
            check = await ValidateAsync(dossierId, ct);
        }
        if (check != "200") throw new InvalidDataException("Cổng không xác nhận mã hồ sơ (chỉ tải được hồ sơ thuộc lượt tra cứu gần nhất). Tra cứu lại tháng nộp của hồ sơ này rồi tải.");
        return await PostFileAsync("tchs/downloadhoso", JsonSerializer.Serialize(new { maHoSo = dossierId }), dossier.Csrf, ct);
    }, ct);

    /// <summary>Tệp thông báo (XML có chữ ký của cơ quan thuế) trên trang chi tiết hồ sơ dossierId.</summary>
    public Task<PortalFile?> DownloadNoticeAsync(string dossierId, string noticeId, CancellationToken ct) => Locked(async () =>
    {
        if (!DvcHtml.IsId(noticeId)) throw new InvalidDataException("Mã thông báo không hợp lệ.");
        var dossier = await OpenDossierAsync(dossierId, ct);
        if (dossier.Notices.All(n => n.Id != noticeId)) throw new InvalidDataException("Cổng không còn liệt kê thông báo này của hồ sơ. Chưa tải tệp.");
        return await PostFileAsync("tchs/downloadthongbao", JsonSerializer.Serialize(new { idTbao = noticeId, loaiTBao = "" }), dossier.Csrf, ct);
    }, ct);

    /// <summary>Đăng xuất dichvucong và bỏ phiên trong RAM.</summary>
    public async Task LogoutAsync()
    {
        if (disposed || csrf == null || !loggedIn) return;
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            using var response = await SendAsync(() => Ajax(HttpMethod.Post, ServicesBase + "logout", new StringContent("", Encoding.UTF8, "application/json")), cts.Token);
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or InvalidDataException) { }
        finally { loggedIn = false; searched = null; openDossier = null; }
    }

    private async Task<DvcHtml.Dossier> OpenDossierAsync(string dossierId, CancellationToken ct)
    {
        RequireLogin();
        if (!DvcHtml.IsDossierId(dossierId)) throw new InvalidDataException("Mã hồ sơ không hợp lệ.");
        if (openDossier is { } open && open.Id == dossierId) return open.Page;
        openDossier = null;
        var html = await GetTextAsync(ServicesBase + "tchs/files/detail/" + Uri.EscapeDataString(dossierId) + "?loai=", ct);
        var page = DvcHtml.DossierDetail(html, dossierId);
        csrf = page.Csrf;
        openDossier = (dossierId, page);
        return page;
    }

    private async Task<string> ValidateAsync(string dossierId, CancellationToken ct) =>
        (await GetTextAsync(ServicesBase + "tchs/validateIdTkhai?idTKhai=" + Uri.EscapeDataString(dossierId), ct)).Trim();

    private static string SearchQuery(DateOnly from, DateOnly to, string captcha) =>
        ServicesBase + "ho-so/search?maNghiepVu=&maTTHC=&maToKhai=&maHoSo=&tuNgay=" + Uri.EscapeDataString(from.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture))
        + "&denNgay=" + Uri.EscapeDataString(to.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)) + "&scope_tdt1=SELF&mstUyQuyen_tdt1=&captcha=" + Uri.EscapeDataString(captcha);

    private async Task<TaxReturnSearchPage> QueryAsync(string url, CancellationToken ct)
    {
        string html;
        using (var response = await SendAsync(() => Htmx(url), ct))
        {
            var text = Encoding.UTF8.GetString(await ReadBoundedAsync(response, MaxPageBytes, ct)).Trim();
            if (response.StatusCode == HttpStatusCode.BadRequest)
            {
                // Cổng trả 400 kèm thông báo dạng text, ví dụ "Mã captcha không chính xác, vui lòng thử lại!".
                var message = text.Length is > 0 and < 300 && !text.Contains('<') ? text : "Cổng từ chối yêu cầu tra cứu.";
                throw message.Contains("captcha", StringComparison.OrdinalIgnoreCase) ? new InvalidDataException("Mã xác nhận tra cứu không đúng. Nhập lại mã trong ảnh mới.") : new InvalidDataException(message);
            }
            EnsureSession(response);
            if (!response.IsSuccessStatusCode) throw new InvalidDataException($"Cổng dịch vụ công trả lỗi HTTP {(int)response.StatusCode} khi tra cứu. Thử lại sau ít phút.");
            html = text;
        }
        var rows = DvcHtml.DossierRows(html);
        var paging = DvcHtml.PageInfo(html) ?? throw new InvalidDataException("Không đọc được số trang kết quả tra cứu. Chưa lưu dữ liệu.");
        return new(rows, paging.Page, paging.TotalPages, paging.TotalRecords);
    }

    private async Task<PortalFile?> PostFileAsync(string path, string json, string token, CancellationToken ct)
    {
        string body;
        using (var response = await SendAsync(() =>
        {
            var request = new HttpRequestMessage(HttpMethod.Post, ServicesBase + path) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
            request.Headers.TryAddWithoutValidation("X-XSRF-TOKEN", token);
            request.Headers.TryAddWithoutValidation("X-Requested-With", "XMLHttpRequest");
            return request;
        }, ct))
        {
            EnsureSession(response);
            body = Encoding.UTF8.GetString(await ReadBoundedAsync(response, MaxFileBytes / 3 * 4 + 64 * 1024, ct));
            if (!response.IsSuccessStatusCode)
                throw new InvalidDataException("Cổng không cho tải tệp: " + (JsonError(body) ?? $"HTTP {(int)response.StatusCode}") + ".");
        }
        try
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            if (!root.TryGetProperty("content", out var content) || content.ValueKind != JsonValueKind.String || content.GetString()!.Length == 0) return null;
            var type = root.TryGetProperty("fileType", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString()! : "";
            var name = root.TryGetProperty("fileName", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString()! : "";
            var extension = Extensions.GetValueOrDefault(type) ?? Extensions.GetValueOrDefault(Path.GetExtension(name).TrimStart('.')) ?? ".bin";
            var bytes = Convert.FromBase64String(content.GetString()!);
            if (bytes.Length > MaxFileBytes) throw new InvalidDataException("Tệp tải từ cổng vượt giới hạn cho phép.");
            return new(extension, bytes);
        }
        catch (Exception ex) when (ex is JsonException or FormatException) { throw new InvalidDataException("Phản hồi tải tệp của cổng không đúng định dạng đã kiểm tra. Chưa lưu tệp."); }
    }

    private static string? JsonError(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            return doc.RootElement.TryGetProperty("error", out var e) && e.ValueKind == JsonValueKind.String && e.GetString()!.Length is > 0 and < 300 ? e.GetString() : null;
        }
        catch (JsonException) { return null; }
    }

    private async Task<byte[]> ImageAsync(string url, CancellationToken ct)
    {
        using var response = await SendAsync(() => new(HttpMethod.Get, url), ct);
        var media = response.Content.Headers.ContentType?.MediaType ?? "";
        var bytes = await ReadBoundedAsync(response, 512 * 1024, ct);
        if (!response.IsSuccessStatusCode || !media.StartsWith("image/", StringComparison.OrdinalIgnoreCase) || bytes.Length < 8)
            throw new InvalidDataException("Không lấy được ảnh CAPTCHA từ cổng dịch vụ công. Thử lại sau ít phút.");
        return bytes;
    }

    /// <summary>Phiên hết hạn: cổng trả 401/403 (htmx kèm HX-Refresh) hoặc chuyển về trang đăng nhập.</summary>
    private void EnsureSession(HttpResponseMessage response)
    {
        var status = (int)response.StatusCode;
        var toLogin = status is >= 300 and < 400 && response.Headers.Location?.ToString().Contains("login", StringComparison.OrdinalIgnoreCase) == true;
        if (status is 401 or 403 || toLogin)
        {
            loggedIn = false; searched = null; openDossier = null;
            throw new AuthenticationRequiredException("Phiên dịch vụ công đã hết hạn. Vui lòng đăng nhập lại (nhập CAPTCHA).");
        }
    }

    private async Task<string> GetTextAsync(string url, CancellationToken ct)
    {
        using var response = await SendAsync(() => new(HttpMethod.Get, url), ct);
        EnsureSession(response);
        if (!response.IsSuccessStatusCode) throw new InvalidDataException($"Cổng dịch vụ công trả lỗi HTTP {(int)response.StatusCode}. Thử lại sau ít phút.");
        return Encoding.UTF8.GetString(await ReadBoundedAsync(response, MaxPageBytes, ct));
    }

    private HttpRequestMessage Htmx(string url)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.TryAddWithoutValidation("HX-Request", "true");
        request.Headers.TryAddWithoutValidation("HX-Target", "table-container");
        if (csrf != null) request.Headers.TryAddWithoutValidation("X-XSRF-TOKEN", csrf);
        request.Headers.Referrer = new Uri(ServicesBase + "tchs");
        return request;
    }

    private HttpRequestMessage Ajax(HttpMethod method, string url, HttpContent content)
    {
        var request = new HttpRequestMessage(method, url) { Content = content };
        request.Headers.TryAddWithoutValidation("X-XSRF-TOKEN", csrf);
        request.Headers.TryAddWithoutValidation("X-Requested-With", "XMLHttpRequest");
        request.Headers.Referrer = new Uri(ServicesBase + "login");
        return request;
    }

    private async Task<HttpResponseMessage> SendAsync(Func<HttpRequestMessage> factory, CancellationToken ct)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        var request = factory();
        var uri = request.RequestUri!;
        if (uri.Scheme != Uri.UriSchemeHttps || !uri.Host.Equals(PublicServicesHost, StringComparison.OrdinalIgnoreCase))
        {
            request.Dispose();
            throw new InvalidOperationException("Chặn gửi cookie phiên dịch vụ công sang domain không được phép.");
        }
        var delay = minimumInterval - (DateTime.UtcNow - lastSentUtc);
        if (delay > TimeSpan.Zero) await Task.Delay(delay, ct);
        lastSentUtc = DateTime.UtcNow;
        try { return await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct); }
        finally { lastSentUtc = DateTime.UtcNow; }
    }

    private static async Task<byte[]> ReadBoundedAsync(HttpResponseMessage response, int limit, CancellationToken ct)
    {
        if (response.Content.Headers.ContentLength > limit) throw new InvalidDataException("Phản hồi cổng dịch vụ công vượt giới hạn cho phép.");
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var buffer = new MemoryStream(); var chunk = new byte[81920]; int read;
        while ((read = await stream.ReadAsync(chunk, ct)) > 0)
        {
            if (buffer.Length + read > limit) throw new InvalidDataException("Phản hồi cổng dịch vụ công vượt giới hạn cho phép.");
            buffer.Write(chunk, 0, read);
        }
        return buffer.ToArray();
    }

    private async Task<T> Locked<T>(Func<Task<T>> action, CancellationToken ct)
    {
        await gate.WaitAsync(ct);
        try { return await action(); } finally { gate.Release(); }
    }
    private Task Locked(Func<Task> action, CancellationToken ct) => Locked(async () => { await action(); return true; }, ct);
    private void RequireLogin() { if (!loggedIn) throw new AuthenticationRequiredException("Chưa đăng nhập dịch vụ công hoặc phiên đã hết hạn. Vui lòng đăng nhập (nhập CAPTCHA)."); }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true; loggedIn = false; csrf = null;
        http.Dispose(); gate.Dispose();
    }
}

/// <summary>Phiên dịch vụ công theo doanh nghiệp trong vòng đời ứng dụng; không lưu cookie xuống đĩa.</summary>
public sealed class EtaxSessions(Func<CookieContainer, HttpMessageHandler>? handlerFactory = null) : IDisposable
{
    private readonly ConcurrentDictionary<Guid, GdtEtaxPortal> sessions = new();
    public GdtEtaxPortal Create() => new(handlerFactory);
    public GdtEtaxPortal? Get(Guid accountId) => sessions.TryGetValue(accountId, out var portal) && portal.IsReady ? portal : null;
    public void Set(Guid accountId, GdtEtaxPortal portal)
    {
        if (sessions.TryRemove(accountId, out var old) && !ReferenceEquals(old, portal)) Close(old);
        sessions[accountId] = portal;
    }
    public void Remove(Guid accountId) { if (sessions.TryRemove(accountId, out var old)) Close(old); }
    private static void Close(GdtEtaxPortal portal) => _ = portal.LogoutAsync().ContinueWith(_ => portal.Dispose(), TaskScheduler.Default);
    public void Dispose() { foreach (var id in sessions.Keys) Remove(id); }
}

/// <summary>Cho hộp thoại CAPTCHA dùng chung: đăng nhập dịch vụ công bằng mật khẩu Thuế điện tử đã lưu, giữ phiên khi MST khớp.</summary>
public sealed class GdtEtaxLoginPortal(EtaxSessions sessions) : ICompanyLoginPortal
{
    private readonly GdtEtaxPortal portal = sessions.Create();
    private bool preserved;
    public async Task<CompanyLoginCaptcha> GetCaptchaAsync(CancellationToken ct) => new(Guid.NewGuid().ToString("N"), "", await portal.GetCaptchaAsync(ct));
    public async Task<PortalCompanyProfile> LoginAsync(string username, string password, string captchaKey, string captchaAnswer, CancellationToken ct)
    {
        await portal.LoginAsync(username, password, captchaAnswer, ct);
        return new(portal.TaxCode, portal.CompanyName, "");
    }
    public void PreserveSession(Guid accountId)
    {
        if (!portal.IsReady) throw new AuthenticationRequiredException();
        sessions.Set(accountId, portal); preserved = true;
    }
    public void Dispose()
    {
        if (preserved) return;
        _ = portal.LogoutAsync().ContinueWith(_ => portal.Dispose(), TaskScheduler.Default);
    }
}
