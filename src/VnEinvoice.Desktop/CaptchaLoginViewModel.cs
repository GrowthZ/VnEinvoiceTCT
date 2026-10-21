using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VnEinvoice.Application;
using VnEinvoice.Core.Models;
using VnEinvoice.Core.Security;

namespace VnEinvoice.Desktop;

/// <summary>Đăng nhập HĐĐT bằng tài khoản/mật khẩu đã lưu của doanh nghiệp; người dùng chỉ nhập CAPTCHA.</summary>
public partial class CaptchaLoginViewModel(ICompanyLoginPortal portal, AccountProfile account, ICaptchaOcrService? ocr = null) : ObservableObject, IDisposable
{
    private readonly ICaptchaOcrService captchaOcr = ocr ?? new CaptchaOcrService();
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
        var image = CaptchaSvgRenderer.Render(captcha.Svg);
        CaptchaImage = image; captchaKey = captcha.Key;
        Message = "Nhập mã trong ảnh rồi bấm Xác nhận.";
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
        var credential = account.Credentials.FirstOrDefault(c => c.Portal == TaxPortalKind.EInvoice);
        if (string.IsNullOrEmpty(credential?.EncryptedPassword)) throw new InvalidDataException("Doanh nghiệp chưa lưu mật khẩu HĐĐT. Vào Doanh nghiệp → Sửa để nhập mật khẩu.");
        var username = credential.LoginName.Trim().Length > 0 ? credential.LoginName.Trim() : account.TaxCode;
        Message = "Đang đăng nhập…";
        var key = captchaKey!; captchaKey = null; // Each challenge is used once, including failed attempts.
        try
        {
            var profile = await portal.LoginAsync(username, WindowsCredentialProtector.Unprotect(credential.EncryptedPassword), key, CaptchaAnswer, ct);
            if (profile.TaxCode != account.TaxCode)
                throw new InvalidDataException($"Tài khoản đăng nhập thuộc MST {profile.TaxCode}, không khớp doanh nghiệp đang chọn ({account.TaxCode}). Phiên không được giữ lại.");
            portal.PreserveSession(account.Id);
            account.IdentityCode = profile.IdentityCode;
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
