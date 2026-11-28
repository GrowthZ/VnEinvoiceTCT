using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using Microsoft.Web.WebView2.Core;
using VnEinvoice.Application;
using VnEinvoice.Infrastructure;

namespace VnEinvoice.Desktop;

/// <summary>Một hóa đơn cần lấy PDF gốc trên trang tra cứu của NCC.</summary>
public sealed class OriginalPdfJob(string label, LookupRequest request, string targetPath)
{
    public string Label { get; } = label;
    public LookupRequest Request { get; } = request;
    public string TargetPath { get; } = targetPath;
    public string Result { get; set; } = "";
    public bool Saved { get; set; }
}

/// <summary>
/// Trình duyệt nhúng (WebView2) mở trang tra cứu của NCC, tự điền MST/mã tra cứu, người dùng giải CAPTCHA nếu trang hỏi.
/// PDF gốc được bắt từ phản hồi mạng hoặc lượt tải về của chính trang đó, kiểm tra %PDF rồi lưu cạnh hóa đơn.
/// Chỉ cho điều hướng trong các host của NCC; không tự giải CAPTCHA.
/// </summary>
public partial class ProviderLookupWindow : Window
{
    private readonly IReadOnlyList<OriginalPdfJob> jobs;
    private readonly string userDataFolder;
    private readonly bool autoAdvance;
    private int index = -1;
    private bool filled;
    private bool advancing;
    private DateTime lastNavigationUtc = DateTime.MinValue;
    /// <summary>Gọi khi lưu xong PDF của một hóa đơn (để cập nhật danh sách bên ngoài).</summary>
    public event Action<OriginalPdfJob>? JobSaved;
    public OriginalPdfJob? Current => index >= 0 && index < jobs.Count ? jobs[index] : null;
    /// <summary>Khoảng nghỉ tối thiểu giữa hai lượt tra cứu, để không dồn request lên trang của NCC.</summary>
    public TimeSpan Pace { get; init; } = TimeSpan.FromSeconds(3);

    public ProviderLookupWindow(IReadOnlyList<OriginalPdfJob> jobs, string userDataFolder, bool autoAdvance = true)
    {
        InitializeComponent();
        this.jobs = jobs; this.userDataFolder = userDataFolder; this.autoAdvance = autoAdvance;
        Loaded += async (_, _) => await StartAsync();
        Closed += (_, _) => { foreach (var job in jobs.Where(j => j.Result.Length == 0)) job.Result = "Chưa tra cứu (đã đóng cửa sổ)"; };
    }

    private async Task StartAsync()
    {
        if (jobs.Count == 0) { Close(); return; }
        try
        {
            Directory.CreateDirectory(userDataFolder);
            var environment = await CoreWebView2Environment.CreateAsync(null, userDataFolder);
            await Web.EnsureCoreWebView2Async(environment);
        }
        catch (Exception ex) when (ex is WebView2RuntimeNotFoundException or COMException or InvalidOperationException or ArgumentException)
        {
            ErrorLog.Write(ex);
            Web.Visibility = Visibility.Collapsed; FallbackText.Visibility = Visibility.Visible;
            index = 0; ShowJob();
            return;
        }
        var core = Web.CoreWebView2;
        core.Settings.IsStatusBarEnabled = false;
        core.Settings.AreDefaultContextMenusEnabled = true;
        core.Settings.IsPasswordAutosaveEnabled = false;
        core.Settings.IsGeneralAutofillEnabled = false;
        core.NavigationStarting += OnNavigationStarting;
        core.NavigationCompleted += OnNavigationCompleted;
        core.NewWindowRequested += OnNewWindowRequested;
        core.WebResourceResponseReceived += OnResponseReceived;
        core.DownloadStarting += OnDownloadStarting;
        await NextAsync();
    }

    private void ShowJob()
    {
        var job = Current;
        if (job == null) return;
        TitleText.Text = $"Hóa đơn {index + 1}/{jobs.Count} • {job.Label} • {job.Request.Provider.Name}";
        CodeText.Text = $"MST người bán: {job.Request.SellerTaxCode}    Mã tra cứu: {job.Request.Code}";
        StatusText.Text = "Đang mở trang tra cứu của nhà cung cấp…";
    }

    private async Task NextAsync()
    {
        if (advancing) return;
        advancing = true;
        try
        {
            index++;
            if (Current is not { } job) { Finish(); return; }
            ShowJob();
            filled = false;
            var wait = Pace - (DateTime.UtcNow - lastNavigationUtc);
            if (wait > TimeSpan.Zero) await Task.Delay(wait);
            if (!IsLoaded || Web.CoreWebView2 == null) return;
            lastNavigationUtc = DateTime.UtcNow;
            Web.CoreWebView2.Navigate(job.Request.StartUrl.AbsoluteUri);
        }
        finally { advancing = false; }
    }

    private void Finish()
    {
        var saved = jobs.Count(j => j.Saved);
        TitleText.Text = $"Xong: đã lưu PDF gốc {saved}/{jobs.Count} hóa đơn";
        CodeText.Text = ""; StatusText.Text = "Có thể đóng cửa sổ.";
        SkipButton.IsEnabled = CopyButton.IsEnabled = ReloadButton.IsEnabled = ExternalButton.IsEnabled = false;
        if (saved == jobs.Count) _ = CloseSoonAsync();
    }
    private async Task CloseSoonAsync() { await Task.Delay(1500); if (IsLoaded) Close(); }

    private void OnNavigationStarting(object? sender, CoreWebView2NavigationStartingEventArgs e)
    {
        if (Current is not { } job) { e.Cancel = true; return; }
        if (!Uri.TryCreate(e.Uri, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps || !job.Request.Provider.OwnsHost(uri.Host))
        {
            e.Cancel = true;
            StatusText.Text = $"Đã chặn mở trang ngoài {job.Request.Provider.Name}: {(uri?.Host ?? e.Uri)}";
        }
    }

    private void OnNewWindowRequested(object? sender, CoreWebView2NewWindowRequestedEventArgs e)
    {
        // Popup/tab mới (vd. nút "Tải PDF") mở ngay trong cửa sổ này nếu thuộc NCC; còn lại bỏ qua.
        e.Handled = true;
        if (Current is { } job && Uri.TryCreate(e.Uri, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps && job.Request.Provider.OwnsHost(uri.Host))
            Web.CoreWebView2.Navigate(uri.AbsoluteUri);
    }

    private async void OnNavigationCompleted(object? sender, CoreWebView2NavigationCompletedEventArgs e)
    {
        if (Current is not { } job || job.Saved) return;
        if (!e.IsSuccess) { StatusText.Text = $"Không mở được trang tra cứu ({e.WebErrorStatus}). Bấm Tải lại trang hoặc Mở bằng trình duyệt."; return; }
        if (filled) { StatusText.Text = job.Request.Provider.UserHint; return; }
        filled = true;
        var (fields, focus, submit) = LookupProviders.Form(job.Request);
        var args = JsonSerializer.Serialize(new { fields = fields.Select(f => new[] { f.Selector, f.Value }), focus, submit });
        try
        {
            // ExecuteScriptAsync không chờ Promise: chạy script async, ghi kết quả vào window.__vnFill rồi đọc lại tối đa 15 giây.
            await Web.CoreWebView2.ExecuteScriptAsync("window.__vnFill = null; (" + job.Request.Provider.FillScript + ")(" + args + ").then(r => window.__vnFill = r, e => window.__vnFill = 'error:' + e);");
            var result = "";
            for (var i = 0; i < 50 && result.Length == 0; i++)
            {
                await Task.Delay(300);
                if (Current != job || job.Saved || Web.CoreWebView2 == null) return;
                result = JsonSerializer.Deserialize<string?>(await Web.CoreWebView2.ExecuteScriptAsync("window.__vnFill")) ?? "";
            }
            if (Current != job || job.Saved) return;
            if (result.Length == 0 || result.StartsWith("error:", StringComparison.Ordinal)) result = "missing:";
            StatusText.Text = result.StartsWith("missing:", StringComparison.Ordinal)
                ? "Chưa tự điền được (trang có thể đã đổi giao diện). Bấm Copy mã rồi dán vào ô mã tra cứu trên trang."
                : (result == "submitted" ? "Đã điền mã và bấm Tra cứu. " : "Đã điền mã. ") + job.Request.Provider.UserHint;
        }
        catch (Exception ex) when (ex is InvalidOperationException or JsonException or COMException)
        {
            ErrorLog.Write(ex);
            StatusText.Text = "Chưa tự điền được. Bấm Copy mã rồi dán vào ô mã tra cứu trên trang.";
        }
    }

    private async void OnResponseReceived(object? sender, CoreWebView2WebResourceResponseReceivedEventArgs e)
    {
        if (Current is not { } job || job.Saved) return;
        try
        {
            if (!Uri.TryCreate(e.Request.Uri, UriKind.Absolute, out var uri) || !job.Request.Provider.OwnsHost(uri.Host) || e.Response.StatusCode != 200) return;
            var type = e.Response.Headers.Contains("Content-Type") ? e.Response.Headers.GetHeader("Content-Type") : "";
            if (!(type.Contains("pdf", StringComparison.OrdinalIgnoreCase) || type.Contains("octet-stream", StringComparison.OrdinalIgnoreCase) || type.Contains("download", StringComparison.OrdinalIgnoreCase))) return;
            using var stream = await e.Response.GetContentAsync();
            if (stream == null) return;
            await AcceptAsync(job, uri, await ReadBoundedAsync(stream));
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException or IOException) { ErrorLog.Write(ex); }
    }

    private void OnDownloadStarting(object? sender, CoreWebView2DownloadStartingEventArgs e)
    {
        // Lượt tải của trang (kể cả blob:) được ghi vào thư mục tạm của phần mềm rồi kiểm tra, không hỏi người dùng nơi lưu.
        if (Current is not { } job) { e.Cancel = true; return; }
        var temp = Path.Combine(userDataFolder, "downloads", Guid.NewGuid().ToString("N") + ".tmp");
        Directory.CreateDirectory(Path.GetDirectoryName(temp)!);
        e.ResultFilePath = temp; e.Handled = true;
        var operation = e.DownloadOperation;
        operation.StateChanged += async (_, _) =>
        {
            if (operation.State == CoreWebView2DownloadState.InProgress) return;
            try
            {
                if (operation.State == CoreWebView2DownloadState.Completed && File.Exists(temp) && new FileInfo(temp).Length <= OriginalPdfStore.MaxBytes && Uri.TryCreate(operation.Uri, UriKind.Absolute, out var uri))
                    await AcceptAsync(job, uri, await File.ReadAllBytesAsync(temp));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { ErrorLog.Write(ex); }
            finally { try { File.Delete(temp); } catch (IOException) { } }
        };
    }

    private async Task AcceptAsync(OriginalPdfJob job, Uri source, byte[] content)
    {
        if (job.Saved || !LookupProviders.IsInvoicePdf(job.Request.Provider, source, content)) return;
        job.Saved = true;
        try
        {
            await Task.Run(() => OriginalPdfStore.SaveAsync(job.TargetPath, content, job.Request.Provider.Name + " • " + source.GetLeftPart(UriPartial.Path), CancellationToken.None));
            job.Result = "Đã lưu PDF gốc";
            JobSaved?.Invoke(job);
            if (Current == job) StatusText.Text = "✓ Đã lưu PDF gốc. " + (autoAdvance && index + 1 < jobs.Count ? "Chuyển sang hóa đơn tiếp theo…" : "");
        }
        catch (InvalidDataException ex)
        {
            job.Saved = false; job.Result = "Lỗi: " + ex.Message;
            if (Current == job) StatusText.Text = "Không lưu được: " + ex.Message;
            return;
        }
        if (autoAdvance && Current == job) { await Task.Delay(1200); if (Current == job) await NextAsync(); }
    }

    private static async Task<byte[]> ReadBoundedAsync(Stream stream)
    {
        using var buffer = new MemoryStream(); var chunk = new byte[81920]; int read;
        while ((read = await stream.ReadAsync(chunk)) > 0)
        {
            if (buffer.Length + read > OriginalPdfStore.MaxBytes) throw new IOException("PDF vượt giới hạn 30 MB.");
            buffer.Write(chunk, 0, read);
        }
        return buffer.ToArray();
    }

    /// <summary>Dòng trạng thái đang hiển thị (dùng cho chẩn đoán/kiểm thử).</summary>
    public string Status => StatusText.Text;
    /// <summary>Chụp nội dung trang đang mở ra PNG (chẩn đoán/kiểm thử). Không có WebView2 thì không làm gì.</summary>
    public async Task CapturePageAsync(Stream png) { if (Web.CoreWebView2 != null) await Web.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, png); }
    private void Copy_Click(object sender, RoutedEventArgs e) { if (Current is { } job) { Clipboard.SetText(job.Request.Code); StatusText.Text = "Đã copy mã tra cứu."; } }
    private void Reload_Click(object sender, RoutedEventArgs e) { if (Current is { } job && Web.CoreWebView2 != null) { filled = false; Web.CoreWebView2.Navigate(job.Request.StartUrl.AbsoluteUri); } }
    private void External_Click(object sender, RoutedEventArgs e)
    {
        if (Current is not { } job) return;
        Clipboard.SetText(job.Request.Code);
        Process.Start(new ProcessStartInfo(job.Request.StartUrl.AbsoluteUri) { UseShellExecute = true });
        StatusText.Text = "Đã mở trình duyệt và copy mã. Tải PDF xong, dùng Gắn PDF gốc trong danh sách hóa đơn.";
    }
    private async void Skip_Click(object sender, RoutedEventArgs e) { if (Current is { } job && !job.Saved) job.Result = "Bỏ qua"; await NextAsync(); }
    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
