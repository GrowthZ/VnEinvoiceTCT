using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using VnEinvoice.Application;
using VnEinvoice.Core.Networking;

namespace VnEinvoice.Infrastructure;

/// <summary>
/// Tra cứu và tải tờ khai đã nộp của một doanh nghiệp: đăng nhập dichvucong.gdt.gov.vn (tài khoản Thuế điện tử + CAPTCHA ảnh),
/// SSO sang thuedientu.gdt.gov.vn/etaxnnt, mở "Tra cứu tờ khai" (module 360103). Luồng và tham số đối chiếu trang thật 28/11/2026,
/// xem docs/API_VERIFICATION.md. Mỗi instance có cookie riêng cho một doanh nghiệp; chỉ giữ trong RAM.
/// Khung dse_* của eTax giữ trạng thái theo phiên nên mọi request được gửi lần lượt.
/// </summary>
public sealed class GdtEtaxPortal : IDisposable
{
    public const string PublicServicesHost = "dichvucong.gdt.gov.vn";
    public const string EtaxHost = "thuedientu.gdt.gov.vn";
    public const string TaxReturnModule = "360103";
    private const string ServicesBase = "https://" + PublicServicesHost + "/tthc/";
    private const string EtaxRequest = "https://" + EtaxHost + "/etaxnnt/Request";
    private const int MaxFileBytes = 50 * 1024 * 1024;
    private const int MaxPageBytes = 8 * 1024 * 1024;
    private static readonly HashSet<string> AllowedExtensions = [".xml", ".xls", ".xlsx", ".pdf", ".zip", ".doc", ".docx", ".txt"];
    private readonly HttpClient http;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly TimeSpan minimumInterval;
    private DateTime lastSentUtc = DateTime.MinValue;
    private string? csrf;
    private EtaxState? state;
    private string? lastGotoUrl;
    private readonly HashSet<string> shownRows = [];
    private string? noticesOf;
    private readonly HashSet<string> shownNotices = [];
    private bool disposed;

    private sealed record EtaxState(string SessionId, string ProcessorId, int PageId);

    public string TaxCode { get; private set; } = "";
    public string CompanyName { get; private set; } = "";
    /// <summary>Đã mở được trang Tra cứu tờ khai và phiên eTax chưa báo hết hạn.</summary>
    public bool IsReady => state != null;

    public GdtEtaxPortal(Func<CookieContainer, HttpMessageHandler>? handlerFactory = null, TimeSpan? minimumInterval = null)
    {
        var cookies = new CookieContainer();
        var handler = handlerFactory?.Invoke(cookies) ?? new HttpClientHandler
        {
            CookieContainer = cookies, UseCookies = true, AllowAutoRedirect = false,
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
        };
        http = new HttpClient(handler, disposeHandler: true) { Timeout = TimeSpan.FromSeconds(70) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/141.0.0.0 Safari/537.36");
        http.DefaultRequestHeaders.AcceptLanguage.ParseAdd("vi-VN, vi;q=0.9, en-US;q=0.8");
        this.minimumInterval = minimumInterval ?? TimeSpan.FromMilliseconds(300);
    }

    /// <summary>Ảnh CAPTCHA PNG của trang đăng nhập dichvucong. Mỗi lần gọi là mã mới, gắn với cookie phiên này.</summary>
    public Task<byte[]> GetCaptchaAsync(CancellationToken ct) => Locked(async () =>
    {
        if (csrf == null)
        {
            var login = await GetTextAsync(ServicesBase + "login", ct);
            csrf = EtaxHtml.MetaCsrf(login) ?? throw new InvalidDataException("Trang đăng nhập Thuế điện tử đã thay đổi (không có mã CSRF). Vui lòng đăng nhập trên dichvucong.gdt.gov.vn.");
        }
        using var response = await SendAsync(() => new(HttpMethod.Get, ServicesBase + "login/getCaptcha?" + DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()), ct);
        var media = response.Content.Headers.ContentType?.MediaType ?? "";
        var bytes = await ReadBoundedAsync(response, 512 * 1024, ct);
        if (!response.IsSuccessStatusCode || !media.StartsWith("image/", StringComparison.OrdinalIgnoreCase) || bytes.Length < 8)
            throw new InvalidDataException("Không lấy được ảnh CAPTCHA từ cổng Thuế điện tử. Thử lại sau ít phút.");
        return bytes;
    }, ct);

    /// <summary>
    /// Đăng nhập "tài khoản Thuế điện tử" đối tượng Doanh nghiệp. Gửi đúng một POST, không tự thử lại.
    /// Sau khi đăng nhập đọc MST/tên trên trang chủ để đối chiếu doanh nghiệp, rồi mở trang Tra cứu tờ khai qua SSO.
    /// </summary>
    public Task LoginAsync(string username, string password, string captcha, CancellationToken ct) => Locked(async () =>
    {
        if (string.IsNullOrWhiteSpace(username) || string.IsNullOrEmpty(password) || string.IsNullOrWhiteSpace(captcha))
            throw new InvalidDataException("Nhập tài khoản, mật khẩu Thuế điện tử và mã CAPTCHA.");
        if (csrf == null) throw new InvalidDataException("CAPTCHA chưa được tải. Vui lòng lấy mã mới.");
        state = null; TaxCode = ""; CompanyName = ""; shownRows.Clear(); noticesOf = null; shownNotices.Clear();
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
            if (!response.IsSuccessStatusCode) throw new InvalidDataException($"Cổng Thuế điện tử từ chối đăng nhập (HTTP {(int)response.StatusCode}). Lấy CAPTCHA mới rồi thử lại sau ít phút.");
        }
        string status, desc;
        try
        {
            using var doc = JsonDocument.Parse(json);
            status = doc.RootElement.TryGetProperty("status", out var s) ? s.ToString() : "";
            desc = doc.RootElement.TryGetProperty("desc", out var d) && d.ValueKind == JsonValueKind.String ? d.GetString()!.Trim() : "";
        }
        catch (JsonException) { throw new InvalidDataException("Phản hồi đăng nhập Thuế điện tử không đúng định dạng đã kiểm tra. Vui lòng đăng nhập trên cổng."); }
        // 200: vào trang chủ; 201: trang chủ kèm khảo sát đánh giá. Mã khác là lỗi, desc là thông báo của cổng.
        if (status is not ("200" or "201"))
        {
            if (desc.Contains(password, StringComparison.Ordinal)) desc = "";
            throw new InvalidDataException(desc.Contains("captcha", StringComparison.OrdinalIgnoreCase)
                ? "Mã CAPTCHA không đúng. Lấy mã mới và nhập lại đúng chữ trong ảnh."
                : "Cổng Thuế điện tử chưa cho đăng nhập: " + (desc.Length > 0 ? desc : "không rõ lý do") + ". Kiểm tra tài khoản/mật khẩu Thuế điện tử đã lưu.");
        }
        var home = await GetTextAsync(ServicesBase + "home", ct);
        var company = EtaxHtml.LoggedInCompany(home)
            ?? throw new InvalidDataException("Đăng nhập thành công nhưng không đọc được MST tổ chức trên trang chủ. Tài khoản có nhiều MST cần chọn MST trên dichvucong.gdt.gov.vn.");
        TaxCode = company.TaxCode; CompanyName = company.Name;
        csrf = EtaxHtml.MetaCsrf(home) ?? csrf; // Spring đổi mã CSRF sau khi đăng nhập.
        await OpenTaxReturnLookupAsync(ct);
    }, ct);

    /// <summary>Tìm theo ngày nộp, một trang 10 tờ khai. Trang 1 gửi form, trang sau theo liên kết phân trang của cổng.</summary>
    public Task<TaxReturnSearchPage> SearchAsync(DateOnly from, DateOnly to, int page, CancellationToken ct) => Locked(async () =>
    {
        if (to.DayNumber - from.DayNumber > 366 || to < from) throw new InvalidDataException("Mỗi lần tra cứu tờ khai tối đa 1 năm.");
        if (page <= 1) return await QueryAsync(from, to, "", ct);
        var url = lastGotoUrl ?? throw new InvalidDataException("Chưa có trang 1 của lượt tra cứu này.");
        var result = ReadResult(await GetEtaxAsync(url + "&pn=" + page.ToString(CultureInfo.InvariantCulture), ct));
        if (result.Page != page) throw new InvalidDataException("Cổng trả về sai trang kết quả. Vui lòng tra cứu lại.");
        return result;
    }, ct);

    /// <summary>Tệp tờ khai (thường XML). null: cổng báo "Không tìm thấy tệp".</summary>
    public Task<PortalFile?> DownloadReturnAsync(string transactionId, CancellationToken ct) => Locked(async () =>
    {
        await ShowRowAsync(transactionId, transactionId, ct);
        return await DownloadAsync("downTkhai", transactionId, ct);
    }, ct);

    /// <summary>Phụ lục/bảng kê nộp kèm tờ khai transactionId (có thể là XLS).</summary>
    public Task<PortalFile?> DownloadAttachmentAsync(string transactionId, string attachmentId, CancellationToken ct) => Locked(async () =>
    {
        await ShowRowAsync(transactionId, attachmentId, ct);
        return await DownloadAsync("downBke", attachmentId, ct);
    }, ct);

    /// <summary>Danh sách thông báo của cơ quan thuế cho một tờ khai.</summary>
    public Task<List<TaxNoticeItem>> NoticesAsync(string transactionId, CancellationToken ct) => Locked(() => ListNoticesAsync(transactionId, ct), ct);

    /// <summary>Tệp thông báo (XML có chữ ký của cơ quan thuế) của tờ khai transactionId.</summary>
    public Task<PortalFile?> DownloadNoticeAsync(string transactionId, string noticeId, CancellationToken ct) => Locked(async () =>
    {
        Id(noticeId);
        // Cổng tải thông báo theo danh sách thông báo đang mở trong phiên.
        if (noticesOf != transactionId || !shownNotices.Contains(noticeId)) await ListNoticesAsync(transactionId, ct);
        var s = RequireState();
        using var response = await SendAsync(() => new(HttpMethod.Post, EtaxRequest)
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["dse_sessionId"] = s.SessionId, ["dse_applicationId"] = "-1", ["dse_operationName"] = "traCuuToKhaiProc", ["dse_pageId"] = s.PageId.ToString(CultureInfo.InvariantCulture),
                ["dse_processorState"] = "dsTBaoViewPage", ["dse_processorId"] = s.ProcessorId, ["dse_errorPage"] = "error_page.jsp",
                ["dse_nextEventName"] = "download", ["pn"] = "1", ["messageId"] = noticeId
            })
        }, ct);
        return await ReadFileAsync(response, ct);
    }, ct);

    /// <summary>Đăng xuất dichvucong (phiên eTax SSO tự hết hạn) và xóa cookie trong RAM.</summary>
    public async Task LogoutAsync()
    {
        if (disposed || csrf == null || TaxCode.Length == 0) return;
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            using var response = await SendAsync(() => Ajax(HttpMethod.Post, ServicesBase + "logout", new StringContent("", Encoding.UTF8, "application/json")), cts.Token);
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or InvalidDataException) { }
        finally { state = null; }
    }

    private async Task<PortalFile?> DownloadAsync(string eventName, string id, CancellationToken ct)
    {
        using var response = await SendAsync(() => new(HttpMethod.Get, RequestUrl("viewTraCuuTkhai", eventName) + "&messageId=" + id), ct);
        return await ReadFileAsync(response, ct);
    }

    private async Task<TaxReturnSearchPage> QueryAsync(DateOnly from, DateOnly to, string transactionId, CancellationToken ct)
    {
        var s = RequireState();
        return ReadResult(await PostEtaxAsync(new()
        {
            ["dse_sessionId"] = s.SessionId, ["dse_applicationId"] = "-1", ["dse_operationName"] = "traCuuToKhaiProc", ["dse_pageId"] = s.PageId.ToString(CultureInfo.InvariantCulture),
            ["dse_processorState"] = "viewTraCuuTkhai", ["dse_processorId"] = s.ProcessorId, ["dse_errorPage"] = "error_page.jsp", ["dse_nextEventName"] = "query",
            ["pn"] = "1", ["maTKhai"] = "00", ["tenTKhai"] = "", ["kieuKy"] = "", ["ma_gd"] = transactionId,
            ["qryFromDate"] = from.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture), ["qryToDate"] = to.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)
        }, ct));
    }

    /// <summary>Đọc trang kết quả và ghi nhớ các dòng đang hiển thị: cổng chỉ cho tải tệp của dòng nằm trong kết quả hiện tại.</summary>
    private TaxReturnSearchPage ReadResult(string html)
    {
        var rows = EtaxHtml.ReturnRows(html);
        var paging = EtaxHtml.PageInfo(html) ?? new(1, rows.Count == 0 ? 0 : 1, rows.Count);
        lastGotoUrl = EtaxHtml.GotoUrl(html);
        shownRows.Clear();
        foreach (var row in rows) { shownRows.Add(row.TransactionId); foreach (var a in row.Attachments) shownRows.Add(a.Id); }
        return new(rows, paging.Page, paging.TotalPages, paging.TotalRecords);
    }

    /// <summary>
    /// Đo 28/11/2026: tải tờ khai của dòng không thuộc kết quả đang hiển thị thì cổng báo "Không tìm thấy tệp".
    /// Khi đó tra đúng mã giao dịch như người dùng nhập ô "Mã giao dịch" (frontend điền ngày nộp theo năm ở ký tự 4–7 của mã 17 số).
    /// </summary>
    private async Task ShowRowAsync(string transactionId, string id, CancellationToken ct)
    {
        Id(transactionId); Id(id);
        if (shownRows.Contains(id)) return;
        if (transactionId.Length != 17 || !int.TryParse(transactionId.AsSpan(3, 4), NumberStyles.None, CultureInfo.InvariantCulture, out var year) || year < 2000)
            throw new InvalidDataException("Mã giao dịch không theo mẫu 17 số của cổng; không tra lại được tờ khai này để tải.");
        var today = DateOnly.FromDateTime(DateTime.Today);
        var to = year < today.Year ? new DateOnly(year, 12, 31) : today;
        var result = await QueryAsync(new(year, 1, 1), to, transactionId, ct);
        if (!shownRows.Contains(id))
            throw new InvalidDataException(result.Items.Count == 0 ? "Cổng không trả về tờ khai khi tra theo mã giao dịch. Chưa tải tệp." : "Cổng không còn liệt kê phụ lục này của tờ khai. Chưa tải tệp.");
    }

    private async Task<List<TaxNoticeItem>> ListNoticesAsync(string transactionId, CancellationToken ct)
    {
        await ShowRowAsync(transactionId, transactionId, ct);
        noticesOf = null; shownNotices.Clear();
        var html = await GetEtaxAsync(RequestUrl("viewTraCuuTkhai", "viewTBao") + "&ctMaGDich=" + transactionId, ct);
        var notices = EtaxHtml.NoticeRows(html);
        var paging = EtaxHtml.PageInfo(html);
        var goTo = EtaxHtml.GotoUrl(html);
        for (var page = 2; paging != null && goTo != null && page <= paging.TotalPages; page++)
            notices.AddRange(EtaxHtml.NoticeRows(await GetEtaxAsync(goTo + "&pn=" + page.ToString(CultureInfo.InvariantCulture), ct)));
        if (paging != null && notices.Count != paging.TotalRecords)
            throw new InvalidDataException($"Cổng báo {paging.TotalRecords} thông báo nhưng chỉ đọc được {notices.Count}. Chưa tải thông báo của tờ khai này.");
        noticesOf = transactionId; foreach (var n in notices) shownNotices.Add(n.Id);
        return notices;
    }

    private async Task OpenTaxReturnLookupAsync(CancellationToken ct)
    {
        string target;
        using (var response = await SendAsync(() => Ajax(HttpMethod.Post, ServicesBase + "sso/redirect-to-service?module=" + TaxReturnModule, new StringContent("")), ct))
        {
            target = Encoding.UTF8.GetString(await ReadBoundedAsync(response, 8 * 1024, ct)).Trim();
            if (!response.IsSuccessStatusCode) throw new InvalidDataException($"Không mở được Tra cứu tờ khai qua cổng dịch vụ công (HTTP {(int)response.StatusCode}).");
        }
        if (!target.StartsWith("https://" + EtaxHost + "/etaxnnt/", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Cổng dịch vụ công trả về địa chỉ Tra cứu tờ khai không thuộc thuedientu.gdt.gov.vn. Đã dừng để bảo vệ phiên đăng nhập.");
        // SSO: 302 → trang JS chuyển tiếp → form tự submit (corpUserLoginProc) → trang kiểm tra plugin ký số (goProcForm)
        // → corporateHomeProc/startTTHC → form tự submit traCuuToKhaiProc → trang Tra cứu tờ khai.
        var html = await GetEtaxAsync(target, ct);
        for (var hop = 0; hop < 10; hop++)
        {
            if (EtaxHtml.Form(html, "traCuuKhaiForm") is { } search)
            {
                state = new(Field(search, "dse_sessionId"), Field(search, "dse_processorId"), PageId(search));
                return;
            }
            if (EtaxHtml.IsSessionTimeout(html)) break;
            if (EtaxHtml.Form(html, "goProcForm") is { } plugin)
            {
                // Trang kiểm tra plugin ký số: khi plugin trả lời, frontend gọi goProc('corporateHomeProc','startTTHC'). Tra cứu không cần ký số.
                plugin.Fields["dse_operationName"] = "corporateHomeProc"; plugin.Fields["dse_nextEventName"] = "startTTHC";
                html = await PostEtaxAsync(plugin.Fields, ct);
            }
            else if (EtaxHtml.Form(html, "mainForm") is { } main && EtaxHtml.AutoSubmits(html, "mainForm"))
            {
                if (EtaxHtml.OperationOverride(html, "mainForm") is { } operation) main.Fields["dse_operationName"] = operation;
                html = await PostEtaxAsync(main.Fields, ct);
            }
            else if (html.Length < 4000 && EtaxHtml.ScriptRedirect(html) is { } next) html = await GetEtaxAsync(next, ct);
            else break;
        }
        throw new InvalidDataException("Đăng nhập thành công nhưng không mở được trang Tra cứu tờ khai của Thuế điện tử. Cổng có thể đã đổi quy trình; vui lòng tra cứu trực tiếp trên cổng.");
    }

    private async Task<string> GetEtaxAsync(string url, CancellationToken ct)
    {
        if (url.StartsWith('/')) url = "https://" + EtaxHost + url;
        return Track(await GetTextAsync(url, ct));
    }
    private async Task<string> PostEtaxAsync(Dictionary<string, string> fields, CancellationToken ct) =>
        Track(await TextAsync(() => new(HttpMethod.Post, EtaxRequest) { Content = new FormUrlEncodedContent(fields) }, ct));

    /// <summary>Giữ dse_pageId mới nhất của phiên; trang timeout thì bỏ phiên và yêu cầu đăng nhập lại.</summary>
    private string Track(string html)
    {
        if (EtaxHtml.IsSessionTimeout(html))
        {
            state = null;
            throw new AuthenticationRequiredException("Phiên Thuế điện tử đã hết hạn. Vui lòng đăng nhập lại (nhập CAPTCHA).");
        }
        if (state != null && (EtaxHtml.Form(html, "traCuuKhaiForm") ?? EtaxHtml.Form(html, "tkhaiForm")) is { } form && form.Fields.ContainsKey("dse_pageId"))
            state = state with { PageId = PageId(form) };
        return html;
    }

    private async Task<string> GetTextAsync(string url, CancellationToken ct) => await TextAsync(() => new(HttpMethod.Get, url), ct);

    /// <summary>Gửi và tự theo chuyển hướng 3xx trong hai host được phép (không theo sang host khác).</summary>
    private async Task<string> TextAsync(Func<HttpRequestMessage> factory, CancellationToken ct)
    {
        var first = factory();
        var current = first.RequestUri!;
        var response = await SendAsync(() => first, ct);
        for (var hop = 0; (int)response.StatusCode is >= 300 and < 400 && hop < 8; hop++)
        {
            var location = response.Headers.Location;
            response.Dispose();
            if (location == null) throw new InvalidDataException("Cổng chuyển hướng thiếu địa chỉ.");
            current = location.IsAbsoluteUri ? location : new Uri(current, location);
            var next = current;
            response = await SendAsync(() => new(HttpMethod.Get, next), ct);
        }
        using (response)
        {
            if (!response.IsSuccessStatusCode) throw new InvalidDataException($"Cổng Thuế điện tử trả lỗi HTTP {(int)response.StatusCode}. Thử lại sau ít phút.");
            return Encoding.UTF8.GetString(await ReadBoundedAsync(response, MaxPageBytes, ct));
        }
    }

    private async Task<PortalFile?> ReadFileAsync(HttpResponseMessage response, CancellationToken ct)
    {
        if (!response.IsSuccessStatusCode) throw new InvalidDataException($"Cổng Thuế điện tử trả lỗi HTTP {(int)response.StatusCode} khi tải tệp.");
        var bytes = await ReadBoundedAsync(response, MaxFileBytes, ct);
        if (response.Content.Headers.ContentDisposition is not { } disposition)
        {
            // Không có tệp: cổng trả lại trang HTML (timeout hoặc "Không tìm thấy tệp").
            var html = Track(Encoding.UTF8.GetString(bytes));
            return EtaxHtml.IsFileMissing(html) ? null : throw new InvalidDataException("Cổng không trả về tệp như mẫu đã kiểm tra. Chưa lưu tệp.");
        }
        var name = (disposition.FileNameStar ?? disposition.FileName ?? "").Trim('"', ' ');
        var extension = Path.GetExtension(name).ToLowerInvariant();
        return new(AllowedExtensions.Contains(extension) ? extension : ".bin", bytes);
    }

    private string RequestUrl(string processorState, string eventName)
    {
        var s = RequireState();
        return $"{EtaxRequest}?dse_sessionId={Uri.EscapeDataString(s.SessionId)}&dse_applicationId=-1&dse_operationName=traCuuToKhaiProc&dse_pageId={s.PageId}"
            + $"&dse_processorState={processorState}&dse_processorId={Uri.EscapeDataString(s.ProcessorId)}&dse_nextEventName={eventName}";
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
        if (uri.Scheme != Uri.UriSchemeHttps || !(uri.Host.Equals(PublicServicesHost, StringComparison.OrdinalIgnoreCase) || uri.Host.Equals(EtaxHost, StringComparison.OrdinalIgnoreCase)))
        {
            request.Dispose();
            throw new InvalidOperationException("Chặn gửi cookie phiên Thuế điện tử sang domain không được phép.");
        }
        var delay = minimumInterval - (DateTime.UtcNow - lastSentUtc);
        if (delay > TimeSpan.Zero) await Task.Delay(delay, ct);
        lastSentUtc = DateTime.UtcNow;
        try { return await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct); }
        finally { lastSentUtc = DateTime.UtcNow; }
    }

    private static async Task<byte[]> ReadBoundedAsync(HttpResponseMessage response, int limit, CancellationToken ct)
    {
        if (response.Content.Headers.ContentLength > limit) throw new InvalidDataException("Phản hồi cổng Thuế điện tử vượt giới hạn cho phép.");
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var buffer = new MemoryStream(); var chunk = new byte[81920]; int read;
        while ((read = await stream.ReadAsync(chunk, ct)) > 0)
        {
            if (buffer.Length + read > limit) throw new InvalidDataException("Phản hồi cổng Thuế điện tử vượt giới hạn cho phép.");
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
    private EtaxState RequireState() => state ?? throw new AuthenticationRequiredException("Chưa đăng nhập Thuế điện tử hoặc phiên đã hết hạn. Vui lòng đăng nhập (nhập CAPTCHA).");
    private static void Id(string id) { if (!EtaxHtml.IsId(id)) throw new InvalidDataException("Mã tờ khai/thông báo không hợp lệ."); }
    private static string Field(EtaxHtml.HtmlForm form, string name) =>
        form.Fields.TryGetValue(name, out var value) && value.Length > 0 ? value : throw new InvalidDataException("Trang Tra cứu tờ khai thiếu " + name + ". Cổng có thể đã đổi cấu trúc.");
    private static int PageId(EtaxHtml.HtmlForm form) => int.TryParse(Field(form, "dse_pageId"), NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : 1;

    public void Dispose()
    {
        if (disposed) return;
        disposed = true; state = null; csrf = null;
        http.Dispose(); gate.Dispose();
    }
}

/// <summary>Phiên Thuế điện tử theo doanh nghiệp trong vòng đời ứng dụng; không lưu cookie xuống đĩa.</summary>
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

/// <summary>Cho hộp thoại CAPTCHA dùng chung: đăng nhập Thuế điện tử bằng mật khẩu đã lưu, giữ phiên khi MST khớp.</summary>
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
