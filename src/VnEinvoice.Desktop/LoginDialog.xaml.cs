using System.Net.Http;
using System.Text.Json;
using System.Windows;
using VnEinvoice.Infrastructure;

namespace VnEinvoice.Desktop;

/// <summary>Hỏi Apps Script (docs/AppLogin.gs) xem tài khoản trong Google Sheet có được dùng phần mềm không.</summary>
public static class AppLogin
{
    // Dán URL Ứng dụng web (…/exec) sau khi triển khai docs/AppLogin.gs. Để trong mã chứ không trong settings.json để người dùng không trỏ sang máy chủ khác.
    public const string ServiceUrl = "https://script.google.com/macros/s/AKfycbxKY40IPlyo7VhbYhKMPCiwjLuAbha5ihYWzpOrDsWFE9ucVmS1-5PhksTmEbqpbVM/exec";
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };

    /// <summary>null = được phép; ngược lại là câu báo lỗi cho người dùng.</summary>
    public static async Task<string?> CheckAsync(string userName, string password)
    {
        if (ServiceUrl.Contains("DAN_DEPLOYMENT_ID")) return null; // chưa gắn Google Sheet: không cần đăng nhập
        try
        {
            // ponytail: mật khẩu nằm trong query (HTTPS nên không lộ trên đường truyền, nhưng có thể vào log của Google); chuyển lại doPost nếu cần.
            return Verdict(await Http.GetStringAsync($"{ServiceUrl}?username={Uri.EscapeDataString(userName)}&password={Uri.EscapeDataString(password)}"));
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { return "Không kết nối được máy chủ đăng nhập. Kiểm tra mạng rồi thử lại."; }
    }

    public static string? Verdict(string body)
    {
        try { var result = JsonSerializer.Deserialize<Result>(body, JsonSerializerOptions.Web); return result is { Ok: true } ? null : result?.Message is { Length: > 0 } m ? m : "Đăng nhập thất bại."; }
        catch (JsonException) { return "Máy chủ đăng nhập trả về dữ liệu không hợp lệ. Liên hệ quản trị viên."; }
    }
    private sealed record Result(bool Ok, string? Message);
}

public partial class LoginDialog : Window
{
    private readonly AppSettings settings;
    public LoginDialog(AppSettings settings)
    {
        InitializeComponent(); this.settings = settings;
        UserName.Text = settings.AppLoginUser;
        Loaded += (_, _) => FocusInput();
    }
    private void FocusInput() { if (UserName.Text.Length > 0) Password.Focus(); else UserName.Focus(); }
    private async void Login_Click(object sender, RoutedEventArgs e)
    {
        var user = UserName.Text.Trim();
        if (user.Length == 0 || Password.Password.Length == 0) { Message.Text = "Nhập tên đăng nhập và mật khẩu."; return; }
        await SubmitAsync(user, Password.Password);
    }
    /// <summary>Gọi với tên/mật khẩu rỗng để hỏi máy chủ Sheet đã có tài khoản chưa; chưa có thì cho vào luôn.</summary>
    public async Task SubmitAsync(string user, string password)
    {
        LoginButton.IsEnabled = false; Message.Text = "Đang kiểm tra tài khoản…";
        var error = await AppLogin.CheckAsync(user, password);
        if (!IsVisible) return; // người dùng đã đóng cửa sổ khi đang chờ
        LoginButton.IsEnabled = true;
        if (error != null) { Message.Text = error; Password.Clear(); FocusInput(); return; }
        if (user.Length > 0)
        {
            settings.AppLoginUser = user;
            try { settings.Save(); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { ErrorLog.Write(ex); }
        }
        DialogResult = true;
    }
}
