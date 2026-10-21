namespace VnEinvoice.Application;

public sealed record CompanyLoginCaptcha(string Key, string Svg);
public sealed record PortalCompanyProfile(string TaxCode, string BusinessName, string RegisteredAddress, string IdentityCode = "");

/// <summary>A short-lived HĐĐT login session; never persists tokens or cookies.</summary>
public interface ICompanyLoginPortal : IDisposable
{
    Task<CompanyLoginCaptcha> GetCaptchaAsync(CancellationToken ct);
    Task<PortalCompanyProfile> LoginAsync(string username, string password, string captchaKey, string captchaAnswer, CancellationToken ct);
    void PreserveSession(Guid accountId);
}
