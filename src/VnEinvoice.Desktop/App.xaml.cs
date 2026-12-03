using System.Globalization;
using System.Windows;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using VnEinvoice.Application;
using VnEinvoice.Core.Security;
using VnEinvoice.Infrastructure;

namespace VnEinvoice.Desktop;

public partial class App : System.Windows.Application
{
    private IHost? host;
    private Mutex? instanceMutex;
    private AppUpdater? updater;
    public App()
    {
        // Ngày luôn dd/MM/yyyy dù Windows để vùng nào (máy en-US từng hiện 10/13/2026): DatePicker đọc CurrentCulture của luồng giao diện.
        // Đặt ở đây (đồng bộ) vì gán CurrentCulture bên trong async OnStartup sẽ bị hoàn lại khi hàm trả về ở lần await đầu.
        var culture = (CultureInfo)CultureInfo.GetCultureInfo("vi-VN").Clone();
        culture.DateTimeFormat.ShortDatePattern = "dd/MM/yyyy"; culture.DateTimeFormat.DateSeparator = "/";
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = culture;
    }
    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        instanceMutex = new Mutex(true, "Local\\VnEinvoiceManager-" + Environment.UserName, out var created);
        if (!created) { MessageBox.Show("Phần mềm đã mở. Vui lòng sử dụng cửa sổ hiện tại."); Shutdown(); return; }
        FrameworkElement.LanguageProperty.OverrideMetadata(typeof(FrameworkElement), new FrameworkPropertyMetadata(System.Windows.Markup.XmlLanguage.GetLanguage("vi-VN")));
        updater = new AppUpdater();
        var update = Task.Run(updater.PrepareAsync); // Tải bản mới chạy nền trong lúc người dùng đăng nhập
        try
        {
            var settings = AppSettings.Load();
            // Hộp thoại đăng nhập là cửa sổ đầu tiên; không để việc đóng nó làm thoát app trước khi cửa sổ chính mở.
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            var login = new LoginDialog(settings);
            login.Loaded += async (_, _) => await login.SubmitAsync("", ""); // Sheet chưa có tài khoản thì tự đóng hộp thoại
            if (login.ShowDialog() != true) { Shutdown(); return; }
            ShutdownMode = ShutdownMode.OnLastWindowClose;
            host = Host.CreateDefaultBuilder().ConfigureServices(services =>
            {
                services.AddSingleton(settings);
                services.AddSingleton(s => new GdtPortalRuntime(s.GetRequiredService<AppSettings>(), sessionStore: new(Path.Combine(AppSettings.DataRoot, "sessions.dat"), WindowsCredentialProtector.Protect, WindowsCredentialProtector.Unprotect)));
                services.AddSingleton(new WorkspaceDatabase(AppSettings.DataRoot));
                services.AddSingleton<IWorkspaceStore>(s => s.GetRequiredService<WorkspaceDatabase>());
                services.AddSingleton<IXmlInvoiceParser, XmlInvoiceParserService>();
                services.AddSingleton<IInvoiceStorage, FileStorage>();
                services.AddSingleton<JobRunner>(); services.AddSingleton<ExcelService>();
                services.AddSingleton<MainViewModel>(); services.AddSingleton<MainWindow>();
            }).Build();
            await host.StartAsync();
            await host.Services.GetRequiredService<WorkspaceDatabase>().InitializeAsync();
            await host.Services.GetRequiredService<JobRunner>().RecoverAsync();
            MainWindow = host.Services.GetRequiredService<MainWindow>();
            MainWindow.Show();
            var main = host.Services.GetRequiredService<MainViewModel>();
            await main.InitializeAsync();
            main.UpdateReady(await update, updater.RestartNow);
        }
        catch (Exception ex)
        {
            ErrorLog.Write(ex);
            MessageBox.Show("Không thể khởi động. Kiểm tra quyền ghi thư mục dữ liệu và phiên bản database.", "VN E-Invoice", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        }
    }
    protected override void OnExit(ExitEventArgs e) { host?.Dispose(); instanceMutex?.Dispose(); updater?.ApplyOnExit(); base.OnExit(e); }
}
public static class ErrorLog
{
    public static void Write(Exception ex)
    {
        try { Directory.CreateDirectory(AppSettings.DataRoot); File.AppendAllText(Path.Combine(AppSettings.DataRoot, "errors.log"), $"{DateTime.UtcNow:O} {ex.GetType().Name} HResult={ex.HResult}\n{ex.StackTrace}\n"); } catch (Exception logError) when (logError is IOException or UnauthorizedAccessException) { }
    }
}
