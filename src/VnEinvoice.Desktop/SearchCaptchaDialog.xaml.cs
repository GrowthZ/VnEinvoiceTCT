using System.Windows;

namespace VnEinvoice.Desktop;

public partial class SearchCaptchaDialog : Window
{
    public SearchCaptchaDialog(SearchCaptchaViewModel viewModel)
    {
        InitializeComponent(); DataContext = viewModel;
        Loaded += async (_, _) => { Answer.Focus(); await viewModel.RefreshCommand.ExecuteAsync(null); Answer.Focus(); Answer.SelectAll(); };
        viewModel.Submitted += () => DialogResult = true;
        Closed += (_, _) => viewModel.Dispose();
    }
}
