using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VnEinvoice.Application;
using VnEinvoice.Core.Models;
using VnEinvoice.Core.Security;

namespace VnEinvoice.Desktop;

/// <summary>
/// Đăng nhập cổng Thuế bằng tài khoản/mật khẩu đã lưu của doanh nghiệp; người dùng chỉ nhập CAPTCHA.
/// HĐĐT: CAPTCHA SVG, tự điền bằng SvgCaptchaSolver (OCR khi không nhận ra). Thuế điện tử (dichvucong): CAPTCHA ảnh chữ thường, người dùng tự nhập.
/// </summary>
public partial class CaptchaLoginViewModel(ICompanyLoginPortal portal, AccountProfile account, ICaptchaOcrService? ocr = null, TaxPortalKind credentialPortal = TaxPortalKind.EInvoice) : ObservableObject, IDisposable
{
    private readonly ICaptchaOcrService captchaOcr = ocr ?? new CaptchaOcrService();
    private string PortalName => credentialPortal == TaxPortalKind.EInvoice ? "HĐĐT" : "Thuế điện tử";
    private string? captchaKey;
    private CancellationTokenSource? operation;
    [ObservableProperty] private string captchaAnswer = "";
    [ObservableProperty] private ImageSource? captchaImage;
    [ObservableProperty] private bool isBusy;
    [ObservableProperty] private string message = "Đang lấy mã CAPTCHA…";
    public string Company => $"{account.BusinessName} • MST {account.TaxCode}";
    public bool LoggedIn { get; private set; }
    public event Action? Succeeded;
    public bool Idle => !IsBusy;
    private bool CanLogin => Idle && captchaKey != null && CaptchaAnswer.Trim().Length > 0;
    partial void OnCaptchaAnswerChanged(string value) => LoginCommand.NotifyCanExecuteChanged();
    partial void OnIsBusyChanged(bool value) { OnPropertyChanged(nameof(Idle)); LoginCommand.NotifyCanExecuteChanged(); RefreshCaptchaCommand.NotifyCanExecuteChanged(); }
    [RelayCommand(CanExecute = nameof(Idle))]
    private Task RefreshCaptchaAsync() => Run(LoadCaptchaAsync);
    private async Task LoadCaptchaAsync(CancellationToken ct)
    {
        captchaKey = null; CaptchaImage = null; CaptchaAnswer = "";
        var captcha = await portal.GetCaptchaAsync(ct);
        if (captcha.Png != null)
        {
            CaptchaImage = DecodePng(captcha.Png); captchaKey = captcha.Key;
            Message = "Nhập mã trong ảnh (đúng chữ hoa/thường như ảnh) rồi bấm Xác nhận.";
            return;
        }
        var image = CaptchaSvgRenderer.Render(captcha.Svg);
        CaptchaImage = image; captchaKey = captcha.Key;
        Message = "Nhập mã trong ảnh rồi bấm Xác nhận.";
        if (SvgCaptchaSolver.Solve(captcha.Svg) is { } solved)
        {
            CaptchaAnswer = solved;
            Message = "Đã tự điền mã CAPTCHA. Bấm Xác nhận để đăng nhập.";
            return;
        }
        try
        {
            var result = await captchaOcr.RecognizeAsync(CaptchaSvgRenderer.ToPng(image), ct);
            ct.ThrowIfCancellationRequested();
            // Confidence is an OCR score, not a calibrated probability of a correct CAPTCHA.
            CaptchaAnswer = result.Confidence >= 0.5f ? result.Text : "";
            Message = result.Text.Length == 0 ? "Chưa đọc được CAPTCHA. Bạn nhập mã trong ảnh rồi bấm Xác nhận."
                : CaptchaAnswer.Length == 0 ? "OCR có độ tin cậy thấp nên chưa điền mã. Bạn nhập tay mã trong ảnh để tránh gửi mã sai."
                : "Đã điền mã gợi ý. Kiểm tra và sửa nếu cần, rồi bấm Xác nhận.";
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            ErrorLog.Write(ex);
            Message = "OCR chưa khả dụng. Bạn nhập mã trong ảnh rồi bấm Xác nhận.";
        }
    }
    [RelayCommand(CanExecute = nameof(CanLogin))]
    private Task LoginAsync() => Run(async ct =>
    {
        var credential = account.Credentials.FirstOrDefault(c => c.Portal == credentialPortal);
        if (string.IsNullOrEmpty(credential?.EncryptedPassword)) throw new InvalidDataException($"Doanh nghiệp chưa lưu mật khẩu {PortalName}. Vào Doanh nghiệp → Sửa để nhập mật khẩu.");
        var username = credential.LoginName.Trim().Length > 0 ? credential.LoginName.Trim() : DefaultLoginName(account, credentialPortal);
        Message = "Đang đăng nhập…";
        var key = captchaKey!; captchaKey = null; // Each challenge is used once, including failed attempts.
        try
        {
            var profile = await portal.LoginAsync(username, WindowsCredentialProtector.Unprotect(credential.EncryptedPassword), key, CaptchaAnswer, ct);
            if (profile.TaxCode != account.TaxCode)
                throw new InvalidDataException($"Tài khoản đăng nhập thuộc MST {profile.TaxCode}, không khớp doanh nghiệp đang chọn ({account.TaxCode}). Phiên không được giữ lại.");
            portal.PreserveSession(account.Id);
            // Số định danh HKD chỉ có trong hồ sơ HĐĐT; đăng nhập Thuế điện tử không được xóa giá trị đã lưu.
            if (credentialPortal == TaxPortalKind.EInvoice) account.IdentityCode = profile.IdentityCode;
            LoggedIn = true; Message = "Đăng nhập thành công.";
            Succeeded?.Invoke();
        }
        catch (Exception ex) when (ex is not OperationCanceledException && !LoggedIn)
        {
            // Cổng yêu cầu CAPTCHA mới sau mỗi lần thử; lỗi vẫn được hiển thị sau khi tải ảnh mới.
            try { await LoadCaptchaAsync(ct); } catch (Exception reload) when (reload is not OperationCanceledException) { ErrorLog.Write(reload); }
            throw;
        }
    });
    /// <summary>Tên đăng nhập mặc định khi để trống: HĐĐT dùng MST; Thuế điện tử dùng tài khoản quản trị "MST-QL" như cổng cấp.</summary>
    public static string DefaultLoginName(AccountProfile account, TaxPortalKind portal) => portal == TaxPortalKind.ETax ? account.TaxCode + "-QL" : account.TaxCode;
    internal static System.Windows.Media.Imaging.BitmapImage DecodePng(byte[] png)
    {
        if (png.Length > 512 * 1024) throw new InvalidDataException("Ảnh CAPTCHA không hợp lệ.");
        var image = new System.Windows.Media.Imaging.BitmapImage();
        image.BeginInit(); image.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad; image.StreamSource = new MemoryStream(png); image.EndInit();
        if (image.PixelWidth > 1000 || image.PixelHeight > 500) throw new InvalidDataException("Kích thước ảnh CAPTCHA không được hỗ trợ.");
        image.Freeze(); return image;
    }
    [RelayCommand] private void Cancel() => operation?.Cancel();
    private async Task Run(Func<CancellationToken, Task> action)
    {
        if (IsBusy) return;
        IsBusy = true; operation = new();
        try { await action(operation.Token); }
        catch (OperationCanceledException) { Message = "Đã hủy hoặc kết nối quá thời gian chờ. Bấm Làm mới để thử lại."; }
        catch (Exception ex)
        {
            ErrorLog.Write(ex);
            Message = ex is InvalidDataException ? ex.Message : "Không thể kết nối cổng Thuế. Kiểm tra mạng rồi bấm Làm mới để thử lại.";
        }
        finally { operation.Dispose(); operation = null; IsBusy = false; }
    }
    public void Dispose() { operation?.Cancel(); captchaKey = null; portal.Dispose(); }
}
