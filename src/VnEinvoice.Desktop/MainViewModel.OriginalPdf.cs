using System.Diagnostics;
using System.Text.Json;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using VnEinvoice.Application;
using VnEinvoice.Core.Models;
using VnEinvoice.Core.Networking;
using VnEinvoice.Infrastructure;

namespace VnEinvoice.Desktop;

/// <summary>PDF gốc từ trang tra cứu của nhà cung cấp hóa đơn (INV-05).</summary>
public partial class MainViewModel
{
    private string OriginalPdfPathFor(AccountProfile account, InvoiceMetadata d) =>
        OriginalPdfStore.PathFor(settings.InvoiceRoot, account.TaxCode, d.IssueDate, d.Direction.ToString(), d.SellerTaxCode, d.InvoiceTemplate, d.InvoiceSymbol, d.InvoiceNumber);
    private string OriginalPdfPathFor(AccountProfile account, StoredInvoice i) =>
        OriginalPdfStore.PathFor(settings.InvoiceRoot, account.TaxCode, i.Detail.IssueDate, i.Direction.ToString(), i.Detail.SellerTaxCode, i.Detail.InvoiceTemplate, i.Detail.InvoiceSymbol, i.Detail.InvoiceNumber);

    /// <summary>Hóa đơn cần lấy PDF gốc, chung cho danh sách cổng Thuế và hóa đơn đã lưu.</summary>
    private sealed record OriginalPdfTarget(string Label, string PdfPath, Func<CancellationToken, Task<InvoiceLookupData>> Lookup, Action Refresh);

    private OriginalPdfTarget Target(AccountProfile account, PortalInvoiceRow row) => new(
        $"{row.Invoice.InvoiceSymbol}/{row.Invoice.InvoiceNumber} • {row.Invoice.SellerName}", row.OriginalPdfPath ??= OriginalPdfPathFor(account, row.Invoice),
        ct => PortalLookupAsync(account, row, ct), row.RefreshOriginalPdf);
    private OriginalPdfTarget Target(AccountProfile account, InvoiceRow row) => new(
        $"{row.Detail.InvoiceSymbol}/{row.Detail.InvoiceNumber} • {row.Detail.SellerName}", row.OriginalPdfPath ??= OriginalPdfPathFor(account, row.Invoice),
        async ct => File.Exists(row.Detail.SourceXmlPath) ? InvoiceLookupReader.FromXml(await File.ReadAllBytesAsync(row.Detail.SourceXmlPath, ct)) : throw new InvalidDataException("Không tìm thấy XML gốc của hóa đơn."),
        row.RefreshOriginalPdf);

    /// <summary>XML đã tải → JSON chi tiết đã lưu cạnh bản in → gọi API chi tiết của cổng (cần phiên HĐĐT) và lưu lại JSON.</summary>
    private async Task<InvoiceLookupData> PortalLookupAsync(AccountProfile account, PortalInvoiceRow row, CancellationToken ct)
    {
        var xml = row.XmlPath ?? row.Stored?.Detail.SourceXmlPath;
        if (File.Exists(xml)) return InvoiceLookupReader.FromXml(await File.ReadAllBytesAsync(xml, ct));
        var json = Path.ChangeExtension(PdfPathFor(account, row.Invoice), ".json");
        if (File.Exists(json)) { using var saved = JsonDocument.Parse(await File.ReadAllBytesAsync(json, ct)); return InvoiceLookupReader.FromPortalJson(saved.RootElement); }
        if (!EnsurePortalSession(account)) throw new AuthenticationRequiredException("Chưa đăng nhập HĐĐT để đọc mã tra cứu của hóa đơn.");
        using var detail = await portalAdapter.GetDetailAsync(account.Id, row.Invoice.Id, ct);
        Directory.CreateDirectory(Path.GetDirectoryName(json)!);
        await File.WriteAllTextAsync(json, detail.RootElement.GetRawText(), ct);
        return InvoiceLookupReader.FromPortalJson(detail.RootElement);
    }

    [RelayCommand] private Task FetchPortalOriginalPdfsAsync() => Run(async ct =>
    {
        var account = RequireAccount();
        if (SelectedOrAllPortalRows("Lấy PDF gốc NCC") is not { } rows) return;
        await FetchOriginalPdfsAsync(rows.Select(r => Target(account, r)).ToList(), ct);
    });
    [RelayCommand] private Task FetchStoredOriginalPdfsAsync() => Run(async ct =>
    {
        var account = RequireAccount();
        var rows = filteredInvoices.Where(r => r.IsSelected).ToList();
        if (rows.Count == 0 && SelectedInvoice != null) rows = [SelectedInvoice];
        if (rows.Count == 0) throw new InvalidDataException("Tích hoặc chọn hóa đơn cần lấy PDF gốc.");
        await FetchOriginalPdfsAsync(rows.Select(r => Target(account, r)).ToList(), ct);
    });

    /// <summary>
    /// Đọc mã tra cứu từng hóa đơn, bỏ qua hóa đơn đã có PDF gốc, gom hóa đơn NCC đã hỗ trợ vào cửa sổ tra cứu;
    /// báo số hóa đơn chưa hỗ trợ theo từng MST NCC để biết nên làm NCC nào tiếp.
    /// </summary>
    private async Task FetchOriginalPdfsAsync(IReadOnlyList<OriginalPdfTarget> targets, CancellationToken ct)
    {
        var jobs = new List<(OriginalPdfJob Job, OriginalPdfTarget Target)>();
        var skipped = new Dictionary<string, int>(); var existing = 0; var errors = 0;
        for (var i = 0; i < targets.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var target = targets[i];
            if (File.Exists(target.PdfPath)) { existing++; continue; }
            Message = $"Đọc mã tra cứu {i + 1}/{targets.Count}: {target.Label}"; ProgressValue = i * 100.0 / targets.Count;
            try
            {
                var (request, reason) = LookupProviders.Plan(await target.Lookup(ct));
                if (request != null) jobs.Add((new(target.Label, request, target.PdfPath), target));
                else skipped[reason] = skipped.GetValueOrDefault(reason) + 1;
            }
            catch (Exception ex) when (ex is InvalidDataException or IOException or JsonException or System.Xml.XmlException or DownloadException or System.Net.Http.HttpRequestException)
            {
                ErrorLog.Write(ex); errors++;
            }
        }
        ProgressValue = 100;
        var saved = 0;
        if (jobs.Count > 0)
        {
            var window = new ProviderLookupWindow(jobs.Select(j => j.Job).ToList(), Path.Combine(AppSettings.DataRoot, "WebView2"));
            // Cửa sổ tạo đầu tiên có thể trở thành MainWindow của WPF; chỉ gán Owner khi có cửa sổ chính khác đang hiện.
            if (System.Windows.Application.Current.MainWindow is { IsVisible: true } main && !ReferenceEquals(main, window)) window.Owner = main;
            window.JobSaved += job => { saved++; jobs.First(j => j.Job == job).Target.Refresh(); };
            window.ShowDialog();
        }
        var notes = new List<string> { $"PDF gốc NCC: đã lưu {saved}/{jobs.Count} hóa đơn tra cứu" };
        if (existing > 0) notes.Add($"{existing} đã có sẵn");
        notes.AddRange(skipped.OrderByDescending(s => s.Value).Select(s => $"{s.Value} HĐ: {s.Key}"));
        if (errors > 0) notes.Add($"{errors} HĐ không đọc được mã tra cứu (xem errors.log)");
        Message = string.Join(" • ", notes) + ".";
    }

    [RelayCommand] private Task AttachPortalOriginalPdfAsync() => Run(ct => SelectedPortalInvoice is { } row ? AttachOriginalPdfAsync(Target(RequireAccount(), row), ct) : throw new InvalidDataException("Chọn một hóa đơn trong danh sách."));
    [RelayCommand] private Task AttachStoredOriginalPdfAsync() => Run(ct => SelectedInvoice is { } row ? AttachOriginalPdfAsync(Target(RequireAccount(), row), ct) : throw new InvalidDataException("Chọn một hóa đơn trong danh sách."));
    /// <summary>PDF tải tay từ trang của NCC (hoặc email người bán gửi): kiểm tra PDF rồi lưu như PDF gốc của hóa đơn.</summary>
    private async Task AttachOriginalPdfAsync(OriginalPdfTarget target, CancellationToken ct)
    {
        var dialog = new OpenFileDialog { Filter = "PDF (*.pdf)|*.pdf", Title = "Chọn PDF gốc của hóa đơn " + target.Label };
        if (dialog.ShowDialog() != true) return;
        if (new FileInfo(dialog.FileName).Length > OriginalPdfStore.MaxBytes) throw new InvalidDataException("PDF vượt 30 MB.");
        if (File.Exists(target.PdfPath)) throw new InvalidDataException("Hóa đơn đã có PDF gốc. Không ghi đè; xóa file cũ trong thư mục nếu cần thay.");
        await OriginalPdfStore.SaveAsync(target.PdfPath, await File.ReadAllBytesAsync(dialog.FileName, ct), "Người dùng gắn: " + Path.GetFileName(dialog.FileName), ct);
        target.Refresh();
        Message = "Đã gắn PDF gốc cho hóa đơn " + target.Label + ".";
    }

    [RelayCommand] private void OpenPortalOriginalPdf() => OpenOriginal(SelectedPortalInvoice?.OriginalPdfPath);
    [RelayCommand] private void OpenStoredOriginalPdf() => OpenOriginal(SelectedInvoice?.OriginalPdfPath);
    private void OpenOriginal(string? path)
    {
        if (File.Exists(path)) Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        else Message = "Hóa đơn chưa có PDF gốc NCC. Bấm Lấy PDF gốc NCC hoặc Gắn PDF gốc.";
    }
}
