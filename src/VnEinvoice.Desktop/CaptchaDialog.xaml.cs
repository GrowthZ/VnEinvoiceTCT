using System.Windows;

namespace VnEinvoice.Desktop;

public partial class CaptchaDialog : Window
{
    public CaptchaDialog(CaptchaLoginViewModel viewModel)
    {
        InitializeComponent(); DataContext = viewModel;
        Loaded += async (_, _) => { await viewModel.RefreshCaptchaCommand.ExecuteAsync(null); Answer.Focus(); Answer.SelectAll(); };
        viewModel.Succeeded += () => DialogResult = true;
        Closing += (_, e) =>
        {
            if (!viewModel.IsBusy || viewModel.LoggedIn) return;
            e.Cancel = true; viewModel.CancelCommand.Execute(null); viewModel.Message = "Đang hủy tác vụ. Đóng lại sau khi kết nối dừng.";
        };
    }
}
