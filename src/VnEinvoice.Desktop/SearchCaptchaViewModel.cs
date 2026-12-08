using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VnEinvoice.Core.Abstractions;

namespace VnEinvoice.Desktop;

/// <summary>
/// Mã CAPTCHA cổng bắt nhập cho từng request tra cứu HĐ máy tính tiền (mỗi kỳ 10 ngày, mỗi trang 50 dòng).
/// SvgCaptchaSolver (hoặc OCR) điền sẵn mã để người dùng kiểm tra và bấm Enter; mã luôn do người dùng xác nhận như trên trang web.
/// </summary>
public partial class SearchCaptchaViewModel(SearchCaptchaRequest request, string company, int remaining, int answered, ICaptchaOcrService ocr) : ObservableObject, IDisposable
{
    private SearchCaptcha? captcha;
    private CancellationTokenSource? loading;
    [ObservableProperty] private string captchaAnswer = "";
    [ObservableProperty] private ImageSource? captchaImage;
    [ObservableProperty] private bool isBusy;
    [ObservableProperty] private string message = "Đang lấy mã CAPTCHA…";
    public string Company => company;
    public string Purpose => request.Purpose.Length == 0 ? "" : char.ToUpper(request.Purpose[0]) + request.Purpose[1..];
    public string Progress => $"Còn {remaining} kỳ 10 ngày (mỗi kỳ ít nhất 1 mã, thêm 1 mã mỗi 50 hóa đơn) • đã nhập {answered} mã";
    public string Error => request.Error ?? "";
    public bool HasError => request.Error != null;
    public SearchCaptchaAnswer? Answer { get; private set; }
    public event Action? Submitted;
    public bool Idle => !IsBusy;
    private bool CanSubmit => Idle && captcha != null && CaptchaAnswer.Trim().Length > 0;
    partial void OnCaptchaAnswerChanged(string value) => SubmitCommand.NotifyCanExecuteChanged();
    partial void OnIsBusyChanged(bool value) { OnPropertyChanged(nameof(Idle)); SubmitCommand.NotifyCanExecuteChanged(); RefreshCommand.NotifyCanExecuteChanged(); }
    [RelayCommand(CanExecute = nameof(Idle))]
    private async Task RefreshAsync()
    {
        IsBusy = true; loading = new();
        try
        {
            captcha = null; CaptchaImage = null; CaptchaAnswer = ""; Message = "Đang lấy mã CAPTCHA…";
            var next = await request.NewCaptchaAsync(loading.Token);
            var image = CaptchaSvgRenderer.Render(next.Svg);
            captcha = next; CaptchaImage = image;
            Message = "Nhập mã trong ảnh rồi bấm Enter.";
            if (SvgCaptchaSolver.Solve(next.Svg) is { } solved)
            {
                CaptchaAnswer = solved;
                Message = "Đã tự điền mã CAPTCHA — bấm Enter.";
                return;
            }
            try
            {
                var result = await ocr.RecognizeAsync(CaptchaSvgRenderer.ToPng(image), loading.Token);
                // Như đăng nhập: điểm OCR thấp thì không điền, tránh gửi mã sai làm phải nhập lại.
                CaptchaAnswer = result.Confidence >= 0.5f ? result.Text : "";
                if (CaptchaAnswer.Length > 0) Message = "Đã điền mã gợi ý — kiểm tra, sửa nếu cần rồi bấm Enter.";
            }
            catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException) { ErrorLog.Write(ex); }
        }
        catch (OperationCanceledException) { Message = "Đã hủy lấy mã. Bấm Làm mới để thử lại."; }
        catch (Exception ex)
        {
            ErrorLog.Write(ex);
            Message = ex is InvalidDataException or VnEinvoice.Application.DownloadException ? ex.Message : "Không lấy được mã CAPTCHA. Kiểm tra mạng rồi bấm Làm mới.";
        }
        finally { loading.Dispose(); loading = null; IsBusy = false; }
    }
    [RelayCommand(CanExecute = nameof(CanSubmit))]
    private void Submit() { Answer = new(captcha!.Key, CaptchaAnswer.Trim()); Submitted?.Invoke(); }
    public void Dispose() => loading?.Cancel();
}
