using System.Text.Json.Serialization;

namespace VnEinvoice.Core.Models;

/// <summary>
/// Chỉ dùng trong RAM. Không lưu/serialize toàn bộ đối tượng này trong SQLite, log, telemetry.
/// </summary>
public sealed class UserSession
{
    public Guid AccountId { get; set; }
    public string TaxCode { get; set; } = string.Empty;

    [JsonIgnore]
    public string? Password { get; set; }

    [JsonIgnore]
    public string? JSessionId { get; set; }

    [JsonIgnore]
    public string? BearerToken { get; set; }

    public DateTimeOffset? AuthenticatedAtUtc { get; set; }

    public void ClearSensitiveData()
    {
        Password = null;
        JSessionId = null;
        BearerToken = null;
        AuthenticatedAtUtc = null;
    }
}
