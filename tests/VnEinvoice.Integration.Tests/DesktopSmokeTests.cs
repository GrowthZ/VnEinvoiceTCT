using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using VnEinvoice.Application;
using VnEinvoice.Core.Models;
using VnEinvoice.Desktop;
using VnEinvoice.Infrastructure;
using Xunit;

namespace VnEinvoice.Integration.Tests;

[Trait("Category", "UI")]
public class DesktopSmokeTests
{
    [Fact]
    public async Task AllPagesAndDialogsRenderWithoutBindingErrors()
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                var app = new System.Windows.Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.GetCultureInfo("vi-VN");
                FrameworkElement.LanguageProperty.OverrideMetadata(typeof(FrameworkElement), new FrameworkPropertyMetadata(System.Windows.Markup.XmlLanguage.GetLanguage("vi-VN")));
                app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/VnEinvoice.Desktop;component/Themes/Light.xaml", UriKind.Relative) });
                var trace = new BindingTrace(); PresentationTraceSources.DataBindingSource.Listeners.Add(trace); PresentationTraceSources.DataBindingSource.Switch.Level = SourceLevels.Error;
                var root = Path.Combine(Path.GetTempPath(), "VnEinvoiceTests", Guid.NewGuid().ToString("N"));
                var db = new WorkspaceDatabase(root); db.InitializeAsync().GetAwaiter().GetResult();
                var settings = new AppSettings { InvoiceRoot = Path.Combine(root, "Invoices") };
                using var portalRuntime = new GdtPortalRuntime(settings);
                var vm = new MainViewModel(db, new(db), new(db, new XmlInvoiceParserService(), new FileStorage(settings)), settings, portalRuntime);
                var window = new MainWindow(vm) { Width = 1092, Height = 614, MinHeight = 600, WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, Top = -20000, ShowInTaskbar = false };
                window.Show();
                var artifacts = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../artifacts/ui")); Directory.CreateDirectory(artifacts);
                vm.PortalInvoices = [new(new() { Direction = InvoiceDirection.Incoming, Origin = "query", ProviderTaxCode = "0106026495-001", InvoiceTemplate = "1", InvoiceSymbol = "C26TAA", InvoiceNumber = "123", IssueDate = new(2026, 7, 1), SellerTaxCode = "0100000009", SellerName = "CÔNG TY BÁN HÀNG KIỂM THỬ", SubTotal = 1000000, TaxAmount = 80000, TotalAmount = 1080000, StatusText = "Hóa đơn mới", ProcessingText = "Đã cấp mã hóa đơn" }) { Stt = 1, IsSelected = true, Status = PortalInvoiceRow.Success },
                    new(new() { Direction = InvoiceDirection.Outgoing, Origin = "sco-query", InvoiceNumber = "7", BuyerName = "KHÁCH LẺ", Status = InvoiceLifecycleStatus.Cancelled, StatusText = "Hóa đơn đã bị hủy", HasXml = false }) { Stt = 2, Status = PortalInvoiceRow.NoXml }];
                vm.Filings.Add(new(new() { Source = FilingRecord.EtaxSource, TransactionId = "11220260000000001", Code = "01/GTGT", FormName = "01/GTGT-TỜ KHAI THUẾ GIÁ TRỊ GIA TĂNG (TT80/2021)", Period = "Q3/2026", FilingKind = "Chính thức", SubmissionCount = 1, SubmittedAt = new(2026, 10, 6, 10, 29, 2), TaxOffice = "Thuế cơ sở kiểm thử", Status = "Cơ quan thuế chấp nhận hồ sơ khai thuế điện tử của NNT", PortalHasFile = true, CheckedAtUtc = DateTime.UtcNow, Documents = [new() { Kind = FilingDocument.Notice, Id = "1", Number = "0001/2026/TB-TĐT", Title = "V/v: Tiếp nhận hồ sơ thuế điện tử" }] }) { Note = "Thành công • 1 thông báo" });
                for (var i = 0; i < vm.Modules.Length; i++)
                {
                    vm.ModuleIndex = i; window.UpdateLayout(); Pump();
                    Render(window, Path.Combine(artifacts, $"page-{i}.png"));
                }
                var account = new AccountProfile { TaxCode = "0100000002", BusinessName = "DOANH NGHIỆP KIỂM THỬ" };
                var invoice = new XmlInvoiceParserService().Parse(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures/invoice.xml")), account);
                using var login = new CaptchaLoginViewModel(new OfflineLoginPortal(), account, new OfflineOcr());
                using var etaxLogin = new CaptchaLoginViewModel(new OfflineLoginPortal(png: true), account, new OfflineOcr(), TaxPortalKind.ETax);
                var searchCaptcha = new SearchCaptchaViewModel(new(InvoiceDirection.Outgoing, "hóa đơn máy tính tiền bán ra • 01/10–10/10/2026 • trang 1", 3, "Cổng Thuế báo mã CAPTCHA chưa đúng hoặc đã hết hạn. Nhập mã trong ảnh mới.",
                    _ => Task.FromResult(new VnEinvoice.Core.Abstractions.SearchCaptcha("synthetic-key", "<svg viewBox=\"0,0,200,40\"><path d=\"M10 10 L30 10 L30 30 Z\" fill=\"#000\"/></svg>"))), account.BusinessName, 3, 2, new OfflineOcr());
                Window[] dialogs = [new LoginDialog(settings), new AccountDialog { DataContext = new AccountEditorViewModel(account) }, new InvoiceDialog { DataContext = new InvoiceRow(invoice) }, new ImportPreviewDialog([new(2, account.TaxCode, account.BusinessName, "", "", false)]), new CaptchaDialog(login), new CaptchaDialog(etaxLogin), new SearchCaptchaDialog(searchCaptcha)];
                foreach (var dialog in dialogs) { dialog.WindowStartupLocation = WindowStartupLocation.Manual; dialog.Left = -20000; dialog.Top = -20000; dialog.ShowInTaskbar = false; dialog.Show(); dialog.UpdateLayout(); Pump(); Render(dialog, Path.Combine(artifacts, dialog.GetType().Name + ".png")); dialog.Close(); }
                Assert.Empty(trace.Errors); window.Close(); app.Shutdown();
                PresentationTraceSources.DataBindingSource.Listeners.Remove(trace);
                var safe = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "VnEinvoiceTests")) + Path.DirectorySeparatorChar;
                if (Path.GetFullPath(root).StartsWith(safe, StringComparison.OrdinalIgnoreCase)) Directory.Delete(root, true);
                done.SetResult();
            }
            catch (Exception ex) { done.SetException(ex); }
        });
        thread.SetApartmentState(ApartmentState.STA); thread.IsBackground = true; thread.Start();
        await done.Task.WaitAsync(TimeSpan.FromSeconds(60));
    }
    private static void Pump() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
    private static void Render(Window window, string path)
    {
        var content = (FrameworkElement)window.Content;
        Assert.True(content.ActualWidth > 0 && content.ActualHeight > 0);
        var bitmap = new RenderTargetBitmap((int)content.ActualWidth, (int)content.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        var background = new DrawingVisual(); using (var drawing = background.RenderOpen()) drawing.DrawRectangle(window.Background ?? Brushes.White, null, new Rect(0, 0, content.ActualWidth, content.ActualHeight));
        bitmap.Render(background); bitmap.Render(content);
        var pixels = new byte[bitmap.PixelWidth * bitmap.PixelHeight * 4]; bitmap.CopyPixels(pixels, bitmap.PixelWidth * 4, 0); Assert.True(pixels.Any(p => p != 0), "WPF render must contain visible pixels.");
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap)); using var stream = File.Create(path); encoder.Save(stream);
    }
    private sealed class BindingTrace : TraceListener
    {
        public List<string> Errors { get; } = [];
        public override void Write(string? message) { if (!string.IsNullOrWhiteSpace(message)) Errors.Add(message); }
        public override void WriteLine(string? message) => Write(message);
    }
    private sealed class OfflineLoginPortal(bool png = false) : ICompanyLoginPortal
    {
        public Task<CompanyLoginCaptcha> GetCaptchaAsync(CancellationToken ct) => Task.FromResult(new CompanyLoginCaptcha(
            "synthetic-key", "<svg viewBox=\"0,0,200,40\"><path d=\"M10 10 L30 10 L30 30 Z\" fill=\"#000\"/></svg>", png ? SyntheticPng() : null));
        /// <summary>Ảnh CAPTCHA PNG 150x38 tổng hợp như dichvucong trả về.</summary>
        private static byte[] SyntheticPng()
        {
            var bitmap = BitmapSource.Create(150, 38, 96, 96, PixelFormats.Gray8, null, Enumerable.Range(0, 150 * 38).Select(i => (byte)(i % 150 < 75 ? 40 : 230)).ToArray(), 150);
            var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap)); using var stream = new MemoryStream(); encoder.Save(stream); return stream.ToArray();
        }
        public Task<PortalCompanyProfile> LoginAsync(string username, string password, string captchaKey, string captchaAnswer, CancellationToken ct) => throw new NotSupportedException();
        public void PreserveSession(Guid accountId) => throw new NotSupportedException();
        public void Dispose() { }
    }
    private sealed class OfflineOcr : ICaptchaOcrService
    {
        public Task<CaptchaOcrResult> RecognizeAsync(byte[] png, CancellationToken ct) => Task.FromResult(new CaptchaOcrResult("ABC123", 0.9f));
    }
}
