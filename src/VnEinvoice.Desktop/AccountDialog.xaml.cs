using System.Windows;
using System.Windows.Controls;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VnEinvoice.Application;
using VnEinvoice.Core.Models;
using VnEinvoice.Core.Security;

namespace VnEinvoice.Desktop;
public partial class AccountEditorViewModel : ObservableObject
{
    private readonly Dictionary<TaxPortalKind, string> originalPasswords;
    private readonly Func<string, CancellationToken, Task<PortalCompanyProfile>>? lookup;
    private bool encryptionFailed;
    public AccountProfile Account { get; }
    public PortalCredential InvoiceCredential => Account.Credentials.Single(c => c.Portal == TaxPortalKind.EInvoice);
    public PortalCredential TaxCredential => Account.Credentials.Single(c => c.Portal == TaxPortalKind.ETax);
    [ObservableProperty] private string error = "";
    [ObservableProperty] private bool clearPasswords;
    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(LookupCommand))] private bool isLookingUp;
    private bool CanLookup => lookup != null && !IsLookingUp;
    [RelayCommand(CanExecute = nameof(CanLookup))]
    private async Task LookupAsync()
    {
        IsLookingUp = true; Error = "Đang tra cứu MST trên cổng Thuế…";
        try
        {
            var company = await lookup!(Account.TaxCode, CancellationToken.None);
            Account.TaxCode = company.TaxCode; Account.BusinessName = company.BusinessName; Account.RegisteredAddress = company.RegisteredAddress;
            OnPropertyChanged(nameof(Account)); Error = "";
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            ErrorLog.Write(ex);
            Error = ex is InvalidDataException ? ex.Message : "Không tra được MST trên cổng Thuế. Kiểm tra mạng rồi thử lại, hoặc nhập tên thủ công.";
        }
        finally { IsLookingUp = false; }
    }
    public AccountEditorViewModel(AccountProfile? source, Func<string, CancellationToken, Task<PortalCompanyProfile>>? lookup = null)
    {
        this.lookup = lookup;
        Account = source == null ? new() : new() { Id = source.Id, TaxCode = source.TaxCode, IdentityCode = source.IdentityCode, BusinessName = source.BusinessName, RegisteredAddress = source.RegisteredAddress, CreatedAtUtc = source.CreatedAtUtc, Credentials = source.Credentials.Select(c => new PortalCredential { Portal = c.Portal, LoginName = c.LoginName, EncryptedPassword = c.EncryptedPassword }).ToList() };
        foreach (var portal in new[] { TaxPortalKind.EInvoice, TaxPortalKind.ETax }) if (!Account.Credentials.Any(c => c.Portal == portal)) Account.Credentials.Add(new() { Portal = portal });
        originalPasswords = Account.Credentials.ToDictionary(c => c.Portal, c => c.EncryptedPassword);
    }
    public void SetPassword(TaxPortalKind portal, string value)
    {
        try
        {
            Account.Credentials.Single(c => c.Portal == portal).EncryptedPassword = value.Length > 0 ? WindowsCredentialProtector.Protect(value) : originalPasswords[portal];
            encryptionFailed = false; Error = "";
        }
        catch (System.Security.Cryptography.CryptographicException) { encryptionFailed = true; Error = "Windows không mã hóa được mật khẩu. Không thể lưu mật khẩu này."; }
    }
    public bool Validate()
    {
        try { if (encryptionFailed && !ClearPasswords) return false; AccountValidation.Validate(Account); if (ClearPasswords) foreach (var c in Account.Credentials) c.EncryptedPassword = ""; Error = ""; return true; }
        catch (InvalidDataException ex) { Error = ex.Message; return false; }
    }
}
public partial class AccountDialog : Window
{
    public AccountDialog() => InitializeComponent();
    private void Save_Click(object sender, RoutedEventArgs e) { if (((AccountEditorViewModel)DataContext).Validate()) DialogResult = true; }
    private void InvoicePassword_Changed(object sender, RoutedEventArgs e) => ((AccountEditorViewModel)DataContext).SetPassword(TaxPortalKind.EInvoice, ((PasswordBox)sender).Password);
    private void TaxPassword_Changed(object sender, RoutedEventArgs e) => ((AccountEditorViewModel)DataContext).SetPassword(TaxPortalKind.ETax, ((PasswordBox)sender).Password);
    /// <summary>Hiện mật khẩu đang gõ bằng TextBox cùng nội dung. Mật khẩu đã lưu không được giải mã ra để hiện.</summary>
    private void ShowPassword_Toggled(object sender, RoutedEventArgs e)
    {
        var (box, text) = sender == ShowInvoicePassword ? (InvoicePassword, InvoicePasswordText) : (TaxPassword, TaxPasswordText);
        var show = ((CheckBox)sender).IsChecked == true;
        if (show) text.Text = box.Password;
        box.Visibility = show ? Visibility.Collapsed : Visibility.Visible; text.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
    }
    /// <summary>Sửa trong ô đang hiện thì đồng bộ về PasswordBox; PasswordChanged lưu như khi gõ vào ô ẩn.</summary>
    private void PasswordText_Changed(object sender, TextChangedEventArgs e)
    {
        var (box, text) = sender == InvoicePasswordText ? (InvoicePassword, InvoicePasswordText) : (TaxPassword, TaxPasswordText);
        if (box.Password != text.Text) box.Password = text.Text;
    }
}
