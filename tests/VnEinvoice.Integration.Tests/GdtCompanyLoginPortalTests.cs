using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using VnEinvoice.Infrastructure;
using VnEinvoice.Core.Models;
using VnEinvoice.Core.Networking;
using Xunit;

namespace VnEinvoice.Integration.Tests;

[Trait("Category", "Integration")]
public sealed class GdtCompanyLoginPortalTests
{
    [Theory]
    [InlineData("/api/captcha", "lấy CAPTCHA", 1)]
    [InlineData("/api/security-taxpayer/authenticate", "đăng nhập", 2)]
    [InlineData("/api/security-taxpayer/profile", "đọc hồ sơ", 3)]
    [InlineData("/api/category/public/dsdkts/0100000001/manager", "lấy thông tin doanh nghiệp", 4)]
    public async Task Forbidden_IdentifiesFailedStage_WithoutBlamingCredentials(string blockedPath, string stage, int expectedCalls)
    {
        var handler = new LoginHandler(blockedPath);
        using var runtime = new GdtPortalRuntime(new() { PortalMinimumIntervalMs = 0 }, _ => handler);
        using var portal = new GdtCompanyLoginPortal(runtime);

        var error = await Assert.ThrowsAsync<InvalidDataException>(async () =>
        {
            var captcha = await portal.GetCaptchaAsync(default);
            await portal.LoginAsync("synthetic-user", "synthetic-password", captcha.Key, "test-answer", default);
        });

        Assert.Contains("HTTP 403", error.Message);
        Assert.Contains(stage, error.Message);
        Assert.DoesNotContain("Kiểm tra quyền tài khoản", error.Message);
        Assert.DoesNotContain("synthetic-user", error.Message);
        Assert.DoesNotContain("synthetic-password", error.Message);
        Assert.DoesNotContain("synthetic-token", error.Message);
        Assert.Equal(expectedCalls, handler.Calls);
        if (expectedCalls > 2) Assert.Contains("Đăng nhập đã thành công", error.Message);
    }

    [Fact]
    public async Task LoginAsync_ValidResponses_UsesTokenForProfileAndCompany()
    {
        var handler = new LoginHandler(null);
        using var runtime = new GdtPortalRuntime(new() { PortalMinimumIntervalMs = 0 }, _ => handler);
        using var portal = new GdtCompanyLoginPortal(runtime);
        var captcha = await portal.GetCaptchaAsync(default);

        var profile = await portal.LoginAsync("synthetic-user", "synthetic-password", captcha.Key, "test-answer", default);

        Assert.Equal("0100000001", profile.TaxCode);
        Assert.Equal("Synthetic company", profile.BusinessName);
        Assert.Equal("Synthetic address, Synthetic ward, Synthetic province", profile.RegisteredAddress);
        Assert.Equal("", profile.IdentityCode);
        Assert.Equal(4, handler.Calls);
    }

    [Fact]
    public async Task LoginAsync_HouseholdBusiness_UsesMstFromTinInfoWhenGroupIdIsPersonalId()
    {
        // Hình dạng hồ sơ HKD thật: groupId là số định danh 12 số, MST 10 số ở tinInfoTT86.mstUTien.
        var handler = new LoginHandler(null, profileBody: new { groupId = "001234567890", tinInfoTT86 = new { mst = "001234567890", mstUTien = "0100000001" } });
        using var runtime = new GdtPortalRuntime(new() { PortalMinimumIntervalMs = 0 }, _ => handler);
        using var portal = new GdtCompanyLoginPortal(runtime);
        var captcha = await portal.GetCaptchaAsync(default);

        var profile = await portal.LoginAsync("synthetic-user", "synthetic-password", captcha.Key, "test-answer", default);

        Assert.Equal("0100000001", profile.TaxCode);
        Assert.Equal("001234567890", profile.IdentityCode);
        Assert.Equal("Synthetic company", profile.BusinessName);
    }

    [Theory]
    [InlineData("{\"message\":\"Mã captcha không đúng\"}", "application/json", "đề cập mã CAPTCHA")]
    [InlineData("{\"details\":\"Mã xác thực đã hết hạn\"}", "application/json", "đề cập mã CAPTCHA")]
    [InlineData("{\"message\":\"Bad credentials synthetic-password\"}", "application/json", "đề cập thông tin đăng nhập")]
    [InlineData("{\"message\":\"Account locked\"}", "application/json", "đề cập tài khoản bị khóa")]
    [InlineData("{\"message\":\"Forbidden synthetic-token\",\"password\":\"synthetic-password\"}", "application/json", "Chưa phân loại")]
    [InlineData("{\"token\":\"captcha synthetic-token\"}", "application/json", "Chưa phân loại")]
    [InlineData("<html>synthetic-password</html>", "text/html", "trang HTML")]
    [InlineData("{broken-json synthetic-token", "application/json", "không có JSON hợp lệ")]
    public async Task Forbidden_ClassifiesErrorFields_WithoutExposingPayloadOrRetrying(string payload, string contentType, string expectedHint)
    {
        var handler = new LoginHandler("/api/security-taxpayer/authenticate", errorBody: payload, errorContentType: contentType);
        using var runtime = new GdtPortalRuntime(new() { PortalMinimumIntervalMs = 0 }, _ => handler);
        using var portal = new GdtCompanyLoginPortal(runtime);
        var captcha = await portal.GetCaptchaAsync(default);

        var error = await Assert.ThrowsAsync<InvalidDataException>(() =>
            portal.LoginAsync("synthetic-user", "synthetic-password", captcha.Key, "test-answer", default));

        Assert.Contains(expectedHint, error.Message);
        Assert.Contains("HTTP 403", error.Message);
        Assert.DoesNotContain("synthetic-password", error.Message);
        Assert.DoesNotContain("synthetic-token", error.Message);
        Assert.DoesNotContain("synthetic-user", error.Message);
        Assert.Equal(2, handler.Calls);
    }

    [Fact]
    public async Task LookupCompanyAsync_WithoutLogin_ReadsPublicRegistry()
    {
        var handler = new LoginHandler(null);
        using var runtime = new GdtPortalRuntime(new() { PortalMinimumIntervalMs = 0 }, _ => handler);
        using var portal = new GdtCompanyLoginPortal(runtime);

        var company = await portal.LookupCompanyAsync(" 0100000001 ", default);

        Assert.Equal(("0100000001", "Synthetic company"), (company.TaxCode, company.BusinessName));
        Assert.Equal(["/api/category/public/dsdkts/0100000001/manager"], handler.Paths);
        await Assert.ThrowsAsync<InvalidDataException>(() => portal.LookupCompanyAsync("123", default));
    }

    [Fact]
    public async Task SavedSession_SurvivesDialogDispose_AndRestoresWithoutCaptchaOrPassword()
    {
        var handlers = new List<LoginHandler>();
        using var runtime = new GdtPortalRuntime(new() { PortalMinimumIntervalMs = 0 }, _ =>
        {
            var handler = new LoginHandler(null);
            handlers.Add(handler);
            return handler;
        });
        var accountId = Guid.NewGuid();
        using (var login = new GdtCompanyLoginPortal(runtime))
        {
            var captcha = await login.GetCaptchaAsync(default);
            await login.LoginAsync("synthetic-user", "synthetic-password", captcha.Key, "test-answer", default);
            login.PreserveSession(accountId);
        }

        using (var restored = new GdtCompanyLoginPortal(runtime, accountId))
            Assert.Equal("0100000001", (await restored.TryRestoreAsync(default))?.TaxCode);

        Assert.Equal(SessionState.Authenticated, runtime.Sessions.Get(new(accountId, TaxPortalKind.EInvoice)).State);
        Assert.Equal(2, handlers.Count);
        Assert.Equal(new[] { "/api/security-taxpayer/profile", "/api/category/public/dsdkts/0100000001/manager" }, handlers[1].Paths);
        using var otherCompany = new GdtCompanyLoginPortal(runtime, Guid.NewGuid());
        Assert.Null(await otherCompany.TryRestoreAsync(default));
        Assert.Equal(2, handlers.Count);
    }

    [Fact]
    public async Task Restore_ServerRejectsExpiredToken_RequiresNewVerificationWithoutRetryLoop()
    {
        var handler = new LoginHandler("/api/security-taxpayer/profile", HttpStatusCode.Unauthorized);
        using var runtime = new GdtPortalRuntime(new() { PortalMinimumIntervalMs = 0 }, _ => handler);
        var accountId = Guid.NewGuid();
        runtime.Sessions.Establish(new(accountId, TaxPortalKind.EInvoice), "synthetic-token");
        using var portal = new GdtCompanyLoginPortal(runtime, accountId);

        Assert.Null(await portal.TryRestoreAsync(default));
        Assert.Null(await portal.TryRestoreAsync(default));

        Assert.Equal(1, handler.Calls);
        Assert.Equal(SessionState.HumanVerificationRequired, runtime.Sessions.Get(new(accountId, TaxPortalKind.EInvoice)).State);
    }

    [Fact]
    public async Task Restore_Forbidden_DoesNotDeleteExistingSession()
    {
        var handler = new LoginHandler("/api/category/public/dsdkts/0100000001/manager");
        using var runtime = new GdtPortalRuntime(new() { PortalMinimumIntervalMs = 0 }, _ => handler);
        var key = new SessionKey(Guid.NewGuid(), TaxPortalKind.EInvoice);
        runtime.Sessions.Establish(key, "synthetic-token");

        using (var portal = new GdtCompanyLoginPortal(runtime, key.AccountId))
            await Assert.ThrowsAsync<InvalidDataException>(() => portal.TryRestoreAsync(default));

        Assert.Equal("synthetic-token", runtime.Sessions.Get(key).Snapshot().Token);
        Assert.Equal(SessionState.Authenticated, runtime.Sessions.Get(key).State);
        Assert.Equal(2, handler.Calls);
    }

    private sealed class LoginHandler(string? blockedPath, HttpStatusCode blockedStatus = HttpStatusCode.Forbidden,
        string errorBody = "synthetic-password synthetic-token", string errorContentType = "text/plain", object? profileBody = null) : HttpMessageHandler
    {
        public int Calls { get; private set; }
        public List<string> Paths { get; } = [];
        private readonly HashSet<Guid> requestIds = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Calls++;
            var path = request.RequestUri!.AbsolutePath;
            Paths.Add(path);
            // Portal blocks requests without a fresh request-id (HTTP 403 before checking CAPTCHA).
            Assert.True(Guid.TryParse(request.Headers.GetValues("request-id").Single(), out var id) && requestIds.Add(id));
            // Company lookup is a public endpoint; only the profile call carries the session token.
            if (path is "/api/security-taxpayer/profile")
                Assert.Equal("synthetic-token", request.Headers.Authorization?.Parameter);
            else
                Assert.Null(request.Headers.Authorization);

            if (path == blockedPath)
                return Task.FromResult(new HttpResponseMessage(blockedStatus)
                {
                    Content = new StringContent(errorBody, System.Text.Encoding.UTF8, errorContentType)
                });

            object body = path switch
            {
                "/api/captcha" => new { key = "synthetic-key", content = "<svg viewBox=\"0 0 200 40\"></svg>" },
                "/api/security-taxpayer/authenticate" => new { token = "synthetic-token" },
                "/api/security-taxpayer/profile" => profileBody ?? new { groupId = "0100000001" },
                "/api/category/public/dsdkts/0100000001/manager" => new { mst = "0100000001", tennnt = "Synthetic company", dctsdchi = "Synthetic address", dctstxa = "", dctsxaten = "Synthetic ward", dctstinhten = "Synthetic province" },
                _ => throw new InvalidOperationException("Unexpected test route.")
            };
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(body) });
        }
    }
}
