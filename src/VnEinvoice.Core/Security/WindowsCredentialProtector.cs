using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;

namespace VnEinvoice.Core.Security;

/// <summary>
/// DPAPI CurrentUser: chỉ tài khoản Windows tương ứng có thể giải mã.
/// Tương lai có thể thay bằng Windows Credential Manager hoặc vault tổ chức.
/// </summary>
[SupportedOSPlatform("windows")]
public static class WindowsCredentialProtector
{
    public static string Protect(string password)
    {
        ArgumentNullException.ThrowIfNull(password);
        var clearBytes = Encoding.UTF8.GetBytes(password);
        try
        {
            var cipherBytes = ProtectedData.Protect(clearBytes, optionalEntropy: null,
                scope: DataProtectionScope.CurrentUser);
            return Convert.ToBase64String(cipherBytes);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(clearBytes);
        }
    }

    public static string Unprotect(string encryptedBase64)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(encryptedBase64);
        var cipherBytes = Convert.FromBase64String(encryptedBase64);
        var clearBytes = ProtectedData.Unprotect(cipherBytes, optionalEntropy: null,
            scope: DataProtectionScope.CurrentUser);
        try
        {
            return Encoding.UTF8.GetString(clearBytes);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(clearBytes);
        }
    }
}
