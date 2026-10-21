namespace VnEinvoice.Core.Models;

public enum TaxPortalKind
{
    EInvoice,
    ETax,
    PublicServices
}

/// <summary>Đại diện một doanh nghiệp; KHÔNG chứa mật khẩu dạng rõ.</summary>
public sealed class AccountProfile
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string TaxCode { get; set; } = string.Empty;
    /// <summary>Số định danh 12 số của HKD/cá nhân (TT86), lấy từ hồ sơ cổng khi đăng nhập; XML hóa đơn ghi số này thay cho MST. Rỗng với doanh nghiệp.</summary>
    public string IdentityCode { get; set; } = string.Empty;
    public string BusinessName { get; set; } = string.Empty;
    public string RegisteredAddress { get; set; } = string.Empty;
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public List<PortalCredential> Credentials { get; set; } = new();
}

/// <summary>EncryptedPassword là ciphertext DPAPI Base64, không phải plain text.</summary>
public sealed class PortalCredential
{
    public TaxPortalKind Portal { get; set; }
    public string LoginName { get; set; } = string.Empty;
    public string EncryptedPassword { get; set; } = string.Empty;
    public DateTimeOffset? LastSuccessfulLoginUtc { get; set; }
}
