using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Net.Http;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VnEinvoice.Application;
using VnEinvoice.Core.Models;
using VnEinvoice.Core.Networking;
using VnEinvoice.Infrastructure;

namespace VnEinvoice.Desktop;

/// <summary>Một tờ khai trên trang Tờ khai thuế: nhập offline hoặc tra cứu từ Thuế điện tử.</summary>
public partial class FilingRow(FilingRecord record) : ObservableObject
{
    public FilingRecord Record { get; } = record;
    [ObservableProperty] private bool isSelected;
    [ObservableProperty] private string note = "";
    public bool FromPortal => Record.Source == FilingRecord.EtaxSource;
    public string SourceText => FromPortal ? $"Cổng eTax {Record.CheckedAtUtc?.ToLocalTime():dd/MM/yyyy HH:mm}" : "Người dùng nhập";
    public string FileMark => File.Exists(Record.Path) ? "✓" : FromPortal && !Record.PortalHasFile ? "Cổng không có" : "";
    public string DocumentsText
    {
        get
        {
            var notices = Record.Documents.Where(d => d.Kind == FilingDocument.Notice).ToList();
            var attachments = Record.Documents.Count(d => d.Kind == FilingDocument.Attachment);
            var text = notices.Count == 0 ? "" : $"{notices.Count(d => File.Exists(d.Path))}/{notices.Count} TB";
            return attachments == 0 ? text : (text.Length > 0 ? text + " • " : "") + $"{attachments} PL";
        }
    }
    public string NoticeTitles => string.Join("\n", Record.Documents.Where(d => d.Kind == FilingDocument.Notice).Select(d => $"{d.Number} — {d.Title} ({d.Date:dd/MM/yyyy HH:mm})"));
    public void Refresh() => OnPropertyChanged(string.Empty);
}

public partial class MainViewModel
{
    private readonly EtaxSessions etaxSessions = new();
    public string[] FilingStatuses { get; } = ["Chưa xác minh", "Bản nháp (người dùng)", "Đã nộp (người dùng)", "Đã chấp nhận (người dùng)", "Bị từ chối (người dùng)"];
    public ObservableCollection<FilingRow> Filings { get; } = [];
    [ObservableProperty] private FilingRow? selectedFiling;
    [ObservableProperty] private string filingCode = "";
    [ObservableProperty] private string filingPeriod = "";
    [ObservableProperty] private string filingStatus = "Chưa xác minh";
    [ObservableProperty] private bool filingSelectAll;
    [ObservableProperty] private string filingSummary = "";
    // Tra cứu theo ngày nộp. Mặc định từ đầu năm trước: gồm cả quyết toán năm nộp quý I.
    [ObservableProperty] private DateTime taxFromDate = new(DateTime.Today.Year - 1, 1, 1);
    [ObservableProperty] private DateTime taxToDate = DateTime.Today;
    public string EtaxSessionText => SelectedAccount is { } a && etaxSessions.Get(a.Id) != null ? "● Đã đăng nhập Thuế điện tử" : "○ Chưa đăng nhập Thuế điện tử";
    partial void OnFilingSelectAllChanged(bool value) { foreach (var row in Filings) row.IsSelected = value; }
    partial void OnSelectedFilingChanged(FilingRow? value)
    {
        FilingCode = value?.Record.Code ?? ""; FilingPeriod = value?.Record.Period ?? ""; FilingStatus = value?.Record.Status ?? "Chưa xác minh";
    }
    private void ShowFilings(IEnumerable<FilingRecord> records)
    {
        Filings.Clear(); FilingSelectAll = false;
        foreach (var record in records.OrderByDescending(f => f.SubmittedAt ?? DateTime.MinValue)) Filings.Add(new(record));
        FilingSummary = $"{Filings.Count} tờ khai • {Filings.Count(r => r.FromPortal)} từ cổng • {Filings.Count(r => File.Exists(r.Record.Path))} đã có tệp";
    }

    [RelayCommand] private Task EtaxLoginAsync() => Run(ct => { LoginEtax(RequireAccount()); return Task.CompletedTask; });
    /// <summary>Hộp thoại CAPTCHA đăng nhập Thuế điện tử bằng tài khoản/mật khẩu đã lưu. Trả về false nếu người dùng hủy.</summary>
    private bool LoginEtax(AccountProfile account)
    {
        if (string.IsNullOrEmpty(account.Credentials.FirstOrDefault(c => c.Portal == TaxPortalKind.ETax)?.EncryptedPassword))
            throw new InvalidDataException($"{account.BusinessName} chưa lưu mật khẩu Thuế điện tử. Vào Doanh nghiệp → Sửa, nhập tài khoản (thường là MST-QL) và mật khẩu Thuế điện tử.");
        using var login = new CaptchaLoginViewModel(new GdtEtaxLoginPortal(etaxSessions), account, credentialPortal: TaxPortalKind.ETax);
        var ok = new CaptchaDialog(login) { Owner = System.Windows.Application.Current.MainWindow }.ShowDialog() == true;
        OnPropertyChanged(nameof(EtaxSessionText));
        Message = ok ? $"Đã đăng nhập Thuế điện tử: {account.BusinessName}." : "Chưa đăng nhập Thuế điện tử.";
        return ok;
    }
    private GdtEtaxPortal? EtaxSession(AccountProfile account) => etaxSessions.Get(account.Id) ?? (LoginEtax(account) ? etaxSessions.Get(account.Id) : null);

    /// <summary>
    /// Tra cứu tờ khai đã nộp theo ngày nộp và lưu danh sách vào máy (cập nhật trạng thái theo cổng, giữ tệp đã tải).
    /// Không suy ra "chưa nộp" khi tra cứu lỗi: lỗi thì không ghi gì.
    /// </summary>
    [RelayCommand] private Task SearchTaxReturnsAsync() => Run(async ct =>
    {
        var account = RequireAccount();
        // Cổng không cho "đến ngày" sau hôm nay.
        var from = DateOnly.FromDateTime(TaxFromDate); var today = DateOnly.FromDateTime(DateTime.Today);
        var to = DateOnly.FromDateTime(TaxToDate); if (to > today) to = today;
        if (from > to) throw new InvalidDataException("Ngày nộp từ phải trước ngày đến (và không sau hôm nay).");
        List<TaxReturnListItem>? items = null;
        for (var attempt = 0; items == null; attempt++)
        {
            if (EtaxSession(account) is not { } portal) return;
            try { items = await SearchAllTaxReturnsAsync(portal, from, to, ct); }
            catch (AuthenticationRequiredException) when (attempt == 0) { etaxSessions.Remove(account.Id); }
        }
        var existing = (await db.FilingsAsync(account.Id, ct)).ToDictionary(f => f.Hash);
        var checkedAt = DateTime.UtcNow; var added = 0;
        foreach (var item in items)
        {
            var key = FilingRecord.EtaxKey(item.TransactionId);
            if (!existing.TryGetValue(key, out var filing)) { filing = new() { AccountId = account.Id, Hash = key }; added++; }
            ApplyPortalItem(filing, item, checkedAt);
            await db.SaveFilingAsync(filing, ct);
        }
        ShowFilings(await db.FilingsAsync(account.Id, ct));
        OnPropertyChanged(nameof(EtaxSessionText)); ProgressValue = 100;
        Message = $"Đã tra cứu {items.Count} tờ khai nộp từ {from:dd/MM/yyyy} đến {to:dd/MM/yyyy} • {added} tờ khai mới. Tích tờ khai rồi bấm \"Tải XML + thông báo\" để lưu tệp.";
    });
    private async Task<List<TaxReturnListItem>> SearchAllTaxReturnsAsync(GdtEtaxPortal portal, DateOnly from, DateOnly to, CancellationToken ct)
    {
        var all = new List<TaxReturnListItem>();
        foreach (var (start, end) in TaxReturnText.SearchWindows(from, to))
        {
            Message = $"Đang tra cứu tờ khai nộp từ {start:dd/MM/yyyy} đến {end:dd/MM/yyyy}…";
            var first = await portal.SearchAsync(start, end, 1, ct);
            var rows = first.Items.ToList();
            for (var page = 2; page <= first.TotalPages; page++)
            {
                Message = $"Đang tra cứu tờ khai nộp từ {start:dd/MM/yyyy} đến {end:dd/MM/yyyy} • trang {page}/{first.TotalPages}…";
                rows.AddRange((await portal.SearchAsync(start, end, page, ct)).Items);
            }
            if (rows.Count != first.TotalRecords)
                throw new InvalidDataException($"Cổng báo {first.TotalRecords} tờ khai nhưng chỉ đọc được {rows.Count} ({start:dd/MM/yyyy}–{end:dd/MM/yyyy}). Chưa lưu kết quả; vui lòng tra cứu lại.");
            all.AddRange(rows);
        }
        return all.DistinctBy(i => i.TransactionId).ToList();
    }
    private static void ApplyPortalItem(FilingRecord filing, TaxReturnListItem item, DateTime checkedAtUtc)
    {
        filing.Source = FilingRecord.EtaxSource; filing.TransactionId = item.TransactionId; filing.FormName = item.FormName; filing.Code = item.FormCode;
        filing.Period = item.Period; filing.FilingKind = item.FilingKind; filing.SubmissionCount = item.SubmissionCount; filing.SupplementNumber = item.SupplementNumber;
        filing.SubmittedAt = item.SubmittedAt; filing.TaxOffice = item.TaxOffice; filing.Status = item.PortalStatus; filing.PortalHasFile = item.HasFile; filing.CheckedAtUtc = checkedAtUtc;
        foreach (var attachment in item.Attachments)
        {
            var doc = filing.Documents.FirstOrDefault(d => d.Kind == FilingDocument.Attachment && d.Id == attachment.Id);
            if (doc == null) filing.Documents.Add(doc = new() { Kind = FilingDocument.Attachment, Id = attachment.Id });
            doc.Title = attachment.Name; doc.Date = attachment.SubmittedAt;
        }
    }

    /// <summary>Tải tệp tờ khai, phụ lục và thông báo của các tờ khai đã tích (chưa tích: toàn bộ tờ khai từ cổng). Tệp đã có thì bỏ qua.</summary>
    [RelayCommand] private Task DownloadTaxReturnsAsync() => Run(async ct =>
    {
        var account = RequireAccount();
        var rows = Filings.Where(r => r.IsSelected && r.FromPortal).ToList();
        if (rows.Count == 0)
        {
            rows = Filings.Where(r => r.FromPortal).ToList();
            if (rows.Count == 0) throw new InvalidDataException("Chưa có tờ khai từ cổng. Bấm \"Tra cứu tờ khai\" trước.");
            if (!Confirm($"Chưa tích tờ khai nào. Tải XML + thông báo cho toàn bộ {rows.Count} tờ khai từ cổng?")) return;
        }
        if (EtaxSession(account) is not { } portal) return;
        var progress = Progress(); int ok = 0, failed = 0;
        for (var i = 0; i < rows.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var row = rows[i];
            progress.Report(new($"Tải tờ khai {row.Record.Code} kỳ {row.Record.Period} ({i + 1}/{rows.Count}) • thành công {ok}, lỗi {failed}", i, rows.Count));
            for (var attempt = 0; ; attempt++)
            {
                try { row.Note = await DownloadFilingAsync(portal, account, row.Record, ct); ok++; break; }
                catch (AuthenticationRequiredException) when (attempt == 0)
                {
                    etaxSessions.Remove(account.Id);
                    if (EtaxSession(account) is not { } renewed) { row.Note = "Lỗi: chưa đăng nhập lại Thuế điện tử"; Message = $"Đã dừng: chưa đăng nhập lại Thuế điện tử • đã tải {ok}/{rows.Count} tờ khai."; return; }
                    portal = renewed;
                }
                catch (Exception ex) when (ex is InvalidDataException or HttpRequestException or IOException || ex is OperationCanceledException && !ct.IsCancellationRequested)
                {
                    ErrorLog.Write(ex); failed++;
                    row.Note = "Lỗi: " + (ex is InvalidDataException ? ex.Message : "mất kết nối cổng hoặc không ghi được tệp");
                    break;
                }
                finally { row.Refresh(); }
            }
            await db.SaveFilingAsync(row.Record, CancellationToken.None);
        }
        progress.Report(new("", rows.Count, rows.Count));
        FilingSummary = $"{Filings.Count} tờ khai • {Filings.Count(r => r.FromPortal)} từ cổng • {Filings.Count(r => File.Exists(r.Record.Path))} đã có tệp";
        Message = $"Đã tải {ok}/{rows.Count} tờ khai • lỗi {failed}. Tệp lưu tại {Path.Combine(settings.InvoiceRoot, account.TaxCode, "ToKhai")}. Xem cột Kết quả tải.";
    });
    private async Task<string> DownloadFilingAsync(GdtEtaxPortal portal, AccountProfile account, FilingRecord filing, CancellationToken ct)
    {
        var folder = TaxReturnFiles.Folder(settings.InvoiceRoot, account.TaxCode, filing);
        var notes = new List<string>();
        if (!File.Exists(filing.Path))
        {
            if (!filing.PortalHasFile) notes.Add("cổng không cung cấp tệp tờ khai này");
            else if (await portal.DownloadReturnAsync(filing.TransactionId, ct) is { } file) filing.Path = await TaxReturnFiles.StoreAsync(folder, "ToKhai", filing.TransactionId, file, account.TaxCode, ct);
            else notes.Add("cổng báo không tìm thấy tệp tờ khai");
        }
        foreach (var attachment in filing.Documents.Where(d => d.Kind == FilingDocument.Attachment && !File.Exists(d.Path)))
        {
            if (await portal.DownloadAttachmentAsync(filing.TransactionId, attachment.Id, ct) is { } file) attachment.Path = await TaxReturnFiles.StoreAsync(folder, "PhuLuc", attachment.Id, file, account.TaxCode, ct);
            else notes.Add("thiếu phụ lục " + attachment.Title);
        }
        var notices = await portal.NoticesAsync(filing.TransactionId, ct);
        foreach (var notice in notices)
        {
            var doc = filing.Documents.FirstOrDefault(d => d.Kind == FilingDocument.Notice && d.Id == notice.Id);
            if (doc == null) filing.Documents.Add(doc = new() { Kind = FilingDocument.Notice, Id = notice.Id });
            doc.Number = notice.Number; doc.Title = notice.Title; doc.Date = notice.SentAt;
            if (File.Exists(doc.Path)) continue;
            if (await portal.DownloadNoticeAsync(filing.TransactionId, notice.Id, ct) is { } file) doc.Path = await TaxReturnFiles.StoreAsync(folder, "ThongBao", notice.Id, file, account.TaxCode, ct);
            else notes.Add("thiếu tệp thông báo " + notice.Number);
        }
        return notes.Count == 0 ? $"Thành công • {notices.Count} thông báo" : "Một phần: " + string.Join("; ", notes);
    }

    /// <summary>Excel trạng thái tờ khai: trạng thái ghi rõ nguồn (cổng lúc tra cứu hay người dùng nhập).</summary>
    [RelayCommand] private Task ExportTaxReturnsAsync() => Run(async ct =>
    {
        var account = RequireAccount();
        if (Filings.Count == 0) throw new InvalidDataException("Chưa có tờ khai để xuất. Bấm \"Tra cứu tờ khai\" trước.");
        var path = SaveFile($"ToKhai_{account.TaxCode}_{DateTime.Now:yyyyMMdd_HHmmss}.xlsx", "Excel (*.xlsx)|*.xlsx"); if (path == null) return;
        await ExcelService.WriteAsync(path, Filings.Select(r => r.Record).Select(f => new
        {
            MST = account.TaxCode, MaGiaoDich = f.TransactionId, MaToKhai = f.Code, ToKhai = f.FormName.Length > 0 ? f.FormName : f.Code, KyTinhThue = f.Period,
            LoaiToKhai = f.FilingKind, LanNop = f.SubmissionCount, LanBoSung = f.SupplementNumber, NgayNop = f.SubmittedAt?.ToString("dd/MM/yyyy HH:mm:ss") ?? "",
            NoiNop = f.TaxOffice, TrangThai = f.Status, NguonTrangThai = f.Source == FilingRecord.EtaxSource ? "Cổng Thuế điện tử" : "Người dùng nhập",
            ThoiDiemTraCuu = f.CheckedAtUtc?.ToLocalTime().ToString("dd/MM/yyyy HH:mm") ?? "",
            ThongBao = string.Join("; ", f.Documents.Where(d => d.Kind == FilingDocument.Notice).Select(d => $"{d.Number} {d.Title}")),
            TepToKhai = File.Exists(f.Path) ? f.Path : ""
        }).ToArray(), ct);
        Message = $"Đã xuất {Filings.Count} tờ khai ra {path}";
        OfferOpenFolder(Path.GetDirectoryName(path)!, path);
    });

    [RelayCommand] private Task OpenFilingFolderAsync() => Run(ct =>
    {
        var account = RequireAccount(); var filing = SelectedFiling?.Record;
        if (filing != null && new[] { filing.Path }.Concat(filing.Documents.Select(d => d.Path)).FirstOrDefault(File.Exists) is { } file) Process.Start("explorer.exe", $"/select,\"{file}\"");
        else { var root = Path.Combine(settings.InvoiceRoot, account.TaxCode, "ToKhai"); Directory.CreateDirectory(root); OpenTrusted(root); }
        return Task.CompletedTask;
    });

    [RelayCommand] private Task ImportFilingAsync() => Run(async ct =>
    {
        var a = RequireAccount(); var path = OpenFile("Tờ khai XML/PDF|*.xml;*.pdf"); if (path == null) return;
        var stored = await Task.Run(() => DocumentService.ImportFilingAsync(path, settings.InvoiceRoot, a.Id, ct), ct);
        var record = new FilingRecord { AccountId = a.Id, Path = stored, Hash = Path.GetFileNameWithoutExtension(stored), Code = FilingCode, Period = FilingPeriod, Status = FilingStatus };
        await db.SaveFilingAsync(record, ct); await LoadAccount(ct); Message = "Đã lưu tờ khai offline. Trạng thái do người dùng nhập.";
    });
    [RelayCommand] private Task SaveFilingAsync() => Run(async ct =>
    {
        var f = SelectedFiling?.Record ?? throw new InvalidDataException("Chọn tờ khai cần sửa.");
        if (f.Source == FilingRecord.EtaxSource) throw new InvalidDataException("Tờ khai tra cứu từ cổng giữ mã, kỳ và trạng thái của cổng; không sửa tay. Bấm \"Tra cứu tờ khai\" để cập nhật trạng thái.");
        f.Code = FilingCode; f.Period = FilingPeriod; f.Status = FilingStatus; await db.SaveFilingAsync(f, ct); await LoadAccount(ct); Message = "Đã lưu thông tin tờ khai.";
    });
    [RelayCommand] private Task OpenFilingAsync() => Run(ct =>
    {
        if (SelectedFiling?.Record is not { } f || !File.Exists(f.Path)) throw new InvalidDataException("Chọn tờ khai đã có tệp (tờ khai từ cổng: bấm \"Tải XML + thông báo\" trước).");
        var extension = Path.GetExtension(f.Path).ToLowerInvariant();
        if (extension == ".xml") Process.Start(new ProcessStartInfo("notepad.exe") { ArgumentList = { Path.GetFullPath(f.Path) }, UseShellExecute = false });
        else if (extension == ".pdf") OpenTrusted(Path.GetFullPath(f.Path));
        else Process.Start("explorer.exe", $"/select,\"{Path.GetFullPath(f.Path)}\"");
        return Task.CompletedTask;
    });
}
