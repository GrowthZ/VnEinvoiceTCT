using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using VnEinvoice.Core.Models;
using VnEinvoice.Core.Networking;

namespace VnEinvoice.Infrastructure;

/// <summary>
/// Giữ phiên đăng nhập HĐĐT qua các lần mở phần mềm, như trình duyệt giữ đăng nhập: đóng rồi mở lại không phải nhập CAPTCHA đăng nhập
/// khi token còn hạn. Cả tệp được mã hóa bằng protect (DPAPI CurrentUser, như mật khẩu đã lưu), nằm riêng ngoài database nên không theo
/// bản sao lưu. Token bị cổng từ chối, đăng xuất hoặc xóa doanh nghiệp thì xóa khỏi tệp; đóng phần mềm thì giữ lại.
/// Ghi/đọc lỗi (tệp hỏng, đổi tài khoản Windows) chỉ làm mất phiên đã giữ: người dùng đăng nhập lại như trước.
/// </summary>
public sealed class PortalSessionStore(string path, Func<string, string> protect, Func<string, string> unprotect, Func<DateTimeOffset>? clock = null)
{
    /// <summary>Token không đọc được hạn (không phải JWT hoặc thiếu exp) thì chỉ giữ chừng này kể từ lúc đăng nhập.</summary>
    public static readonly TimeSpan FallbackLifetime = TimeSpan.FromHours(12);
    /// <summary>Không khôi phục token sắp hết hạn: dùng chưa được bao lâu đã phải đăng nhập lại.</summary>
    private static readonly TimeSpan MinimumRemaining = TimeSpan.FromMinutes(5);
    private readonly object sync = new();
    private readonly Func<DateTimeOffset> now = clock ?? (() => DateTimeOffset.UtcNow);
    private Dictionary<Guid, Entry>? entries;
    private ISessionManager? attached;
    private sealed record Entry(string Token, DateTimeOffset ExpiresAt);

    /// <summary>Nạp các phiên còn hạn vào sessions rồi theo dõi: đăng nhập thành công thì lưu, bị từ chối/đăng xuất thì xóa.</summary>
    public void Attach(ISessionManager sessions)
    {
        lock (sync)
        {
            var current = Load(); var at = now();
            foreach (var (accountId, entry) in current.Where(e => e.Value.ExpiresAt - at >= MinimumRemaining).ToList())
                sessions.Establish(new(accountId, TaxPortalKind.EInvoice), entry.Token, entry.ExpiresAt);
            // Bỏ phiên đã hết hạn khỏi tệp.
            if (current.Values.Any(e => e.ExpiresAt - at < MinimumRemaining)) { entries = current.Where(e => e.Value.ExpiresAt - at >= MinimumRemaining).ToDictionary(); Save(); }
            attached = sessions;
        }
        sessions.StateChanged += OnStateChanged; sessions.LoggedOut += OnLoggedOut;
    }
    /// <summary>Gọi trước khi đóng runtime: SessionManager.Dispose đăng xuất mọi phiên, việc đó không được xóa phiên đã giữ.</summary>
    public void Detach()
    {
        ISessionManager? sessions;
        lock (sync) { sessions = attached; attached = null; }
        if (sessions == null) return;
        sessions.StateChanged -= OnStateChanged; sessions.LoggedOut -= OnLoggedOut;
    }
    private void OnStateChanged(SessionKey key, SessionState state)
    {
        if (key.PortalId != TaxPortalKind.EInvoice) return;
        lock (sync)
        {
            if (attached == null) return;
            if (state == SessionState.Authenticated && attached.Get(key).Snapshot() is { Token: { } token, Usable: true } snapshot)
            {
                var expires = snapshot.ExpiresAt ?? ReadExpiry(token) ?? now() + FallbackLifetime;
                var current = Load();
                if (current.TryGetValue(key.AccountId, out var saved) && saved.Token == token && saved.ExpiresAt == expires) return;
                current[key.AccountId] = new(token, expires); Save();
            }
            else if (state == SessionState.HumanVerificationRequired) Remove(key.AccountId);
        }
    }
    private void OnLoggedOut(SessionKey key)
    {
        if (key.PortalId != TaxPortalKind.EInvoice) return;
        lock (sync) { if (attached != null) Remove(key.AccountId); }
    }
    private void Remove(Guid accountId) { if (Load().Remove(accountId)) Save(); }

    /// <summary>Hạn trong claim exp của JWT (giây Unix); null nếu token không phải JWT đọc được.</summary>
    public static DateTimeOffset? ReadExpiry(string token)
    {
        var parts = token.Split('.');
        if (parts.Length != 3) return null;
        try
        {
            var payload = parts[1].Replace('-', '+').Replace('_', '/');
            payload = payload.PadRight(payload.Length + (4 - payload.Length % 4) % 4, '=');
            using var json = JsonDocument.Parse(Convert.FromBase64String(payload));
            return json.RootElement.ValueKind == JsonValueKind.Object && json.RootElement.TryGetProperty("exp", out var exp) && exp.TryGetInt64(out var seconds)
                ? DateTimeOffset.FromUnixTimeSeconds(seconds) : null;
        }
        catch (Exception ex) when (ex is FormatException or JsonException or ArgumentOutOfRangeException) { return null; }
    }

    private Dictionary<Guid, Entry> Load()
    {
        if (entries != null) return entries;
        entries = [];
        try
        {
            if (!File.Exists(path)) return entries;
            var data = JsonSerializer.Deserialize<Dictionary<Guid, Entry>>(unprotect(File.ReadAllText(path, Encoding.UTF8)));
            foreach (var (id, entry) in data ?? []) if (id != Guid.Empty && !string.IsNullOrWhiteSpace(entry?.Token)) entries[id] = entry;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException or FormatException or JsonException) { }
        return entries;
    }
    private void Save()
    {
        try
        {
            if (entries is not { Count: > 0 }) { File.Delete(path); return; }
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            var temp = path + ".tmp";
            File.WriteAllText(temp, protect(JsonSerializer.Serialize(entries)), Encoding.UTF8);
            File.Move(temp, path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException) { }
    }
}
