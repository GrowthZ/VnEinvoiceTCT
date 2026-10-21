using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using VnEinvoice.Application;
using VnEinvoice.Core.Networking;
using VnEinvoice.Core.Models;

namespace VnEinvoice.Infrastructure;

/// <summary>Routes/schema observed in the official portal frontend; see docs/API_VERIFICATION.md.</summary>
public sealed class GdtCompanyLoginPortal : ICompanyLoginPortal
{
    private readonly GdtPortalRuntime runtime;
    private readonly bool ownsRuntime;
    private readonly SessionKey session;
    private bool preserved;
    private string? challengeKey;
    private DateTimeOffset challengeCreated;

    public GdtCompanyLoginPortal(GdtPortalRuntime? runtime = null, Guid? accountId = null)
    {
        ownsRuntime = runtime == null;
        this.runtime = runtime ?? new(new AppSettings());
        session = new(accountId ?? Guid.NewGuid(), TaxPortalKind.EInvoice);
    }
    public async Task<CompanyLoginCaptcha> GetCaptchaAsync(CancellationToken ct)
    {
        challengeKey = null;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct); timeout.CancelAfter(TimeSpan.FromSeconds(30));
        using var response = await SendAsync(HttpMethod.Get, "/api/captcha", null, timeout.Token);
        using var json = await ReadJson(response, timeout.Token);
        var key = RequiredString(json.RootElement, "key");
        var svg = RequiredString(json.RootElement, "content");
        if (!svg.TrimStart().StartsWith("<svg", StringComparison.Ordinal) || svg.Length > 250_000)
            throw new InvalidDataException("Định dạng CAPTCHA đã thay đổi. Vui lòng dùng cổng Thuế để đăng nhập.");
        challengeKey = key; challengeCreated = DateTimeOffset.UtcNow;
        return new(key, svg);
    }
    public async Task<PortalCompanyProfile> LoginAsync(string username, string password, string captchaKey, string captchaAnswer, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(username) || string.IsNullOrEmpty(password) || string.IsNullOrWhiteSpace(captchaAnswer))
            throw new InvalidDataException("Nhập tài khoản, mật khẩu và mã CAPTCHA.");
        if (string.IsNullOrEmpty(challengeKey) || challengeKey != captchaKey || DateTimeOffset.UtcNow - challengeCreated > TimeSpan.FromMinutes(2))
            throw new InvalidDataException("CAPTCHA đã hết hạn hoặc chưa được tải. Vui lòng lấy mã mới.");
        challengeKey = null; // Each challenge is used once, including failed attempts.
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct); timeout.CancelAfter(TimeSpan.FromSeconds(45));
        var token = timeout.Token;
        try
        {
            using var authResponse = await SendAsync(HttpMethod.Post, "/api/security-taxpayer/authenticate",
                new { username = username.Trim(), password, ckey = captchaKey, cvalue = captchaAnswer.Trim() }, token);
            using var auth = await ReadJson(authResponse, token);
            runtime.Sessions.Establish(session, RequiredString(auth.RootElement, "token"));
            return await ReadCompanyProfileAsync(token);
        }
        catch { runtime.Sessions.SetState(session, SessionState.HumanVerificationRequired); throw; }
    }
    public async Task<PortalCompanyProfile?> TryRestoreAsync(CancellationToken ct)
    {
        var existing = runtime.Sessions.Get(session);
        if (existing.State != SessionState.Authenticated || !existing.Snapshot().Usable) return null;
        // A read-only connectivity check must not destroy the existing account session on dispose.
        preserved = true;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(45));
        try { return await ReadCompanyProfileAsync(timeout.Token); }
        catch (AuthenticationRequiredException) { return null; }
    }
    private async Task<PortalCompanyProfile> ReadCompanyProfileAsync(CancellationToken token)
    {
            using var profileResponse = await SendAsync(HttpMethod.Get, "/api/security-taxpayer/profile", null, token);
            using var profile = await ReadJson(profileResponse, token);
            var groupId = RequiredString(profile.RootElement, "groupId");
            var taxCode = groupId;
            // HKD/cá nhân (TT86): groupId là số định danh 12 số (XML hóa đơn ghi số này), MST 10 số nằm ở tinInfoTT86.mstUTien (đã kiểm tra trên cổng 15/10/2026).
            if (!AccountValidation.IsTaxCode(taxCode) && profile.RootElement.TryGetProperty("tinInfoTT86", out var tin)) taxCode = OptionalString(tin, "mstUTien");
            if (!AccountValidation.IsTaxCode(taxCode)) throw new InvalidDataException("Hồ sơ đăng nhập không trả về MST doanh nghiệp được hỗ trợ. Không suy MST từ tên đăng nhập.");
            return await LookupCompanyAsync(taxCode, token) with { IdentityCode = taxCode == groupId ? "" : groupId };
    }
    /// <summary>Tên/địa chỉ theo MST qua API công khai của cổng (không cần đăng nhập).</summary>
    public async Task<PortalCompanyProfile> LookupCompanyAsync(string taxCode, CancellationToken ct)
    {
        taxCode = taxCode.Trim();
        if (!AccountValidation.IsTaxCode(taxCode)) throw new InvalidDataException("MST phải có 10 chữ số hoặc 10 chữ số-3 chữ số chi nhánh.");
        // /api/category/dsdkts/{mst} (cần token) có tài khoản không trả tennnt; bản public/manager (frontend dùng ở
        // invoiceManagerCheckUser) trả đủ tên và địa chỉ.
        using var companyResponse = await SendAsync(HttpMethod.Get, "/api/category/public/dsdkts/" + Uri.EscapeDataString(taxCode) + "/manager", null, ct);
        using var company = await ReadJson(companyResponse, ct);
        var data = company.RootElement;
        if (RequiredString(data, "mst") != taxCode) throw new InvalidDataException("MST trong thông tin doanh nghiệp không khớp MST yêu cầu. Chưa lưu dữ liệu.");
        var name = RequiredString(data, "tennnt");
        // Như frontend: mã đơn vị hành chính có thể trống, khi đó dùng trường tên (*ten).
        string Field(string code, string named) { var value = OptionalString(data, code); return value.Length > 0 ? value : OptionalString(data, named); }
        var address = string.Join(", ", new[] { OptionalString(data, "dctsdchi"), Field("dctstxa", "dctsxaten"), Field("dctsthuyen", "dctshuyenten"), Field("dctstinh", "dctstinhten") }.Where(s => s.Length > 0));
        return new(taxCode, name, address);
    }
    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, object? body, CancellationToken ct)
    {
        var response = await runtime.Client.SendAsync(session, () =>
        {
            var request = new HttpRequestMessage(method, path);
            request.Headers.TryAddWithoutValidation("Origin", "https://hoadondientu.gdt.gov.vn");
            request.Headers.Referrer = new Uri("https://hoadondientu.gdt.gov.vn/");
            if (body != null) request.Content = JsonContent.Create(body);
            return request;
        }, ct, authenticated: path == "/api/security-taxpayer/profile");
        if (response.IsSuccessStatusCode) return response;
        var stage = path switch
        {
            "/api/captcha" => "lấy CAPTCHA",
            "/api/security-taxpayer/authenticate" => "đăng nhập",
            "/api/security-taxpayer/profile" => "đọc hồ sơ",
            _ => "lấy thông tin doanh nghiệp"
        };
        var authenticated = runtime.Sessions.Get(session).Snapshot().Usable;
        var message = response.StatusCode switch
        {
            HttpStatusCode.BadRequest or HttpStatusCode.Unauthorized => "Đăng nhập chưa thành công hoặc phiên hết hạn. Kiểm tra tài khoản, mật khẩu và lấy CAPTCHA mới.",
            HttpStatusCode.Forbidden => (authenticated ? "Đăng nhập đã thành công. " : "")
                + $"Cổng Thuế từ chối yêu cầu ở bước {stage} (HTTP 403). "
                + "Phản hồi này chưa đủ để kết luận tài khoản hoặc mật khẩu sai. "
                + "Vui lòng ghi lại bước lỗi để kiểm tra kết nối ứng dụng với cổng Thuế.",
            HttpStatusCode.TooManyRequests => "Cổng Thuế đang giới hạn số yêu cầu. Vui lòng chờ rồi thử lại.",
            _ => "Cổng Thuế không phản hồi hợp lệ. Vui lòng thử lại sau."
        };
        using (response)
        {
            var hint = await ReadErrorHintAsync(response, ct);
            throw new InvalidDataException(message + " " + hint);
        }
    }
    private static async Task<string> ReadErrorHintAsync(HttpResponseMessage response, CancellationToken ct)
    {
        var mediaType = response.Content.Headers.ContentType?.MediaType;
        if (string.Equals(mediaType, "text/html", StringComparison.OrdinalIgnoreCase))
            return "Cổng trả về trang HTML thay vì JSON; cần kiểm tra trang trung gian hoặc lớp bảo vệ truy cập.";
        try
        {
            using var json = await ReadJson(response, ct);
            // Classify only the portal's error fields. Never display or log raw responses that may echo credentials.
            var detail = (OptionalString(json.RootElement, "message") + " " + OptionalString(json.RootElement, "details")).ToLowerInvariant();
            if (detail.Contains("captcha") || detail.Contains("mã xác thực") || detail.Contains("mã kiểm tra") || detail.Contains("mã bảo mật"))
                return "Phản hồi cổng đề cập mã CAPTCHA/xác thực. Lấy ảnh mới trong chính cửa sổ này và nhập tay đúng mã; không dùng mã từ trình duyệt hoặc phiên khác.";
            if (detail.Contains("locked") || detail.Contains("bị khóa"))
                return "Phản hồi cổng đề cập tài khoản bị khóa. Kiểm tra thông báo trên trang HĐĐT chính thức trước khi thử tiếp.";
            if (detail.Contains("password") || detail.Contains("mật khẩu") || detail.Contains("credentials"))
                return "Phản hồi cổng đề cập thông tin đăng nhập/mật khẩu. Kiểm tra bằng một lần đăng nhập mới trên trang HĐĐT; phiên trình duyệt đang mở chưa xác nhận mật khẩu hiện tại.";
            return "Chưa phân loại được lý do từ message/details của cổng. Cần đối chiếu phản hồi trên trang HĐĐT chính thức; không tự động thử lại.";
        }
        catch (InvalidDataException)
        {
            return "Phản hồi lỗi không có JSON hợp lệ trong giới hạn cho phép; chưa xác định được lý do từ chối.";
        }
    }
    internal static async Task<JsonDocument> ReadJson(HttpResponseMessage response, CancellationToken ct)
    {
        // Bound even chunked responses; never log raw authentication/profile payloads.
        const int limit = 1024 * 1024;
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var buffer = new MemoryStream(); var bytes = new byte[8192];
        int count;
        while ((count = await stream.ReadAsync(bytes, ct)) > 0)
        {
            if (buffer.Length + count > limit) throw new InvalidDataException("Phản hồi cổng Thuế vượt giới hạn cho phép.");
            await buffer.WriteAsync(bytes.AsMemory(0, count), ct);
        }
        try { return JsonDocument.Parse(buffer.ToArray(), new JsonDocumentOptions { MaxDepth = 32 }); }
        catch (JsonException) { throw new InvalidDataException("Cấu trúc phản hồi cổng Thuế đã thay đổi. Chưa thể lấy thông tin doanh nghiệp."); }
    }
    private static string RequiredString(JsonElement data, string field)
    {
        var value = OptionalString(data, field);
        return value.Length > 0 ? value : throw new InvalidDataException("Phản hồi cổng Thuế thiếu trường bắt buộc: " + field + ". Chưa thể lấy thông tin doanh nghiệp.");
    }
    private static string OptionalString(JsonElement data, string field) => data.ValueKind == JsonValueKind.Object && data.TryGetProperty(field, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString()!.Trim() : "";
    public void PreserveSession(Guid accountId)
    {
        var snapshot = runtime.Sessions.Get(session).Snapshot();
        if (!snapshot.Usable) throw new AuthenticationRequiredException();
        if (accountId != session.AccountId) runtime.Sessions.Establish(new(accountId, session.PortalId), snapshot.Token!, snapshot.ExpiresAt);
        else preserved = true;
    }
    public void Dispose()
    {
        if (!preserved) runtime.Sessions.Logout(session);
        if (ownsRuntime) runtime.Dispose();
    }
}
