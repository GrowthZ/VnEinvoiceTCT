using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Net.Http;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VnEinvoice.Application;
using VnEinvoice.Core.Models;
using VnEinvoice.Core.Networking;
using VnEinvoice.Infrastructure;

namespace VnEinvoice.Desktop;

/// <summary>Một tờ khai trên trang Tờ khai thuế: nhập offline hoặc tra cứu hồ sơ đã nộp trên dịch vụ công.</summary>
public partial class FilingRow(FilingRecord record) : ObservableObject
{
    public FilingRecord Record { get; } = record;
    [ObservableProperty] private bool isSelected;
    [ObservableProperty] private string note = "";
    public bool FromPortal => Record.FromPortal;
    public string SourceText => Record.Source switch
    {
        FilingRecord.DvcSource => $"Dịch vụ công {Record.CheckedAtUtc?.ToLocalTime():dd/MM/yyyy HH:mm}",
        FilingRecord.EtaxSource => $"Thuế điện tử (bản cũ) {Record.CheckedAtUtc?.ToLocalTime():dd/MM/yyyy HH:mm}",
        _ => "Người dùng nhập"
    };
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
    public string NoticeTitles => string.Join("\n", Record.Documents.Where(d => d.Kind == FilingDocument.Notice)
        .Select(d => (d.Number.Length > 0 ? d.Number + " — " : "") + $"{d.Title} ({d.Date:dd/MM/yyyy HH:mm})"));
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
    // Tra cứu theo ngày nộp, tối đa 30 ngày mỗi lượt như cổng. Mặc định tháng đầu quý hiện tại; chọn "từ ngày" thì "đến ngày" về cuối tháng đó.
    [ObservableProperty] private DateTime taxFromDate = TaxReturnText.DefaultSearchMonth(DateOnly.FromDateTime(DateTime.Today)).From.ToDateTime(TimeOnly.MinValue);
    [ObservableProperty] private DateTime taxToDate = TaxReturnText.DefaultSearchMonth(DateOnly.FromDateTime(DateTime.Today)).To.ToDateTime(TimeOnly.MinValue);
    // Ô "Mã xác nhận" của trang Tra cứu hồ sơ: cổng đòi mã mới ở mỗi lượt tìm kiếm.
    [ObservableProperty] private ImageSource? taxCaptchaImage;
    [ObservableProperty] private string taxCaptchaAnswer = "";
    public string EtaxSessionText => SelectedAccount is { } a && etaxSessions.Get(a.Id) != null ? "● Đã đăng nhập dịch vụ công" : "○ Chưa đăng nhập dịch vụ công";
    partial void OnTaxFromDateChanged(DateTime value) => TaxToDate = TaxReturnText.MonthEnd(DateOnly.FromDateTime(value)).ToDateTime(TimeOnly.MinValue);
    partial void OnFilingSelectAllChanged(bool value) { foreach (var row in Filings) row.IsSelected = value; }
    partial void OnSelectedFilingChanged(FilingRow? value)
    {
        FilingCode = value?.Record.Code ?? ""; FilingPeriod = value?.Record.Period ?? ""; FilingStatus = value?.Record.Status ?? "Chưa xác minh";
    }
    private void ShowFilings(IEnumerable<FilingRecord> records)
    {
        Filings.Clear(); FilingSelectAll = false;
        foreach (var record in records.OrderByDescending(f => f.SubmittedAt ?? DateTime.MinValue)) Filings.Add(new(record));
        UpdateFilingSummary();
    }
    private void UpdateFilingSummary() =>
        FilingSummary = $"{Filings.Count} tờ khai • {Filings.Count(r => r.FromPortal)} từ cổng • {Filings.Count(r => File.Exists(r.Record.Path))} đã có tệp";

    [RelayCommand] private Task EtaxLoginAsync() => Run(async ct => { if (LoginEtax(RequireAccount()) is { } portal) await LoadTaxCaptchaAsync(portal, ct); });
    /// <summary>Hộp thoại CAPTCHA đăng nhập dịch vụ công bằng tài khoản/mật khẩu Thuế điện tử đã lưu. null nếu người dùng hủy.</summary>
    private GdtEtaxPortal? LoginEtax(AccountProfile account)
    {
        if (string.IsNullOrEmpty(account.Credentials.FirstOrDefault(c => c.Portal == TaxPortalKind.ETax)?.EncryptedPassword))
            throw new InvalidDataException($"{account.BusinessName} chưa lưu mật khẩu Thuế điện tử. Vào Doanh nghiệp → Sửa, nhập tài khoản (thường là MST-QL) và mật khẩu Thuế điện tử (dùng để đăng nhập dichvucong.gdt.gov.vn).");
        etaxSessions.Remove(account.Id); TaxCaptchaImage = null; TaxCaptchaAnswer = "";
        using var login = new CaptchaLoginViewModel(new GdtEtaxLoginPortal(etaxSessions), account, credentialPortal: TaxPortalKind.ETax);
        var ok = new CaptchaDialog(login) { Owner = System.Windows.Application.Current.MainWindow }.ShowDialog() == true;
        OnPropertyChanged(nameof(EtaxSessionText));
        Message = ok ? $"Đã đăng nhập dịch vụ công: {account.BusinessName}." : "Chưa đăng nhập dịch vụ công.";
        return ok ? etaxSessions.Get(account.Id) : null;
    }
    private GdtEtaxPortal? EtaxSession(AccountProfile account) => etaxSessions.Get(account.Id) ?? LoginEtax(account);

    [RelayCommand] private Task RefreshTaxCaptchaAsync() => Run(async ct =>
    {
        var account = RequireAccount();
        if (EtaxSession(account) is { } portal) await LoadTaxCaptchaAsync(portal, ct);
    });
    private async Task LoadTaxCaptchaAsync(GdtEtaxPortal portal, CancellationToken ct)
    {
        TaxCaptchaImage = null; TaxCaptchaAnswer = "";
        TaxCaptchaImage = CaptchaLoginViewModel.DecodePng(await portal.GetSearchCaptchaAsync(ct));
    }

    /// <summary>
    /// "Tra cứu hồ sơ đã nộp trên DVC" theo ngày nộp với mã xác nhận người dùng nhập, đọc đủ mọi trang rồi lưu danh sách vào máy
    /// (cập nhật trạng thái theo cổng, giữ tệp đã tải). Tra cứu lỗi thì không ghi gì: không suy ra "chưa nộp".
    /// </summary>
    [RelayCommand] private Task SearchTaxReturnsAsync() => Run(async ct =>
    {
        var account = RequireAccount();
        var from = DateOnly.FromDateTime(TaxFromDate); var to = DateOnly.FromDateTime(TaxToDate);
        if (from > to) throw new InvalidDataException("Ngày nộp từ phải trước hoặc bằng ngày đến.");
        if (to.DayNumber - from.DayNumber > TaxReturnText.MaxSearchDays) throw new InvalidDataException($"Cổng chỉ cho tra cứu tối đa {TaxReturnText.MaxSearchDays} ngày mỗi lượt. Chọn trong một tháng (chọn \"từ ngày\" thì \"đến ngày\" tự về cuối tháng).");
        if (EtaxSession(account) is not { } portal) return;
        var captcha = TaxCaptchaAnswer.Trim();
        if (TaxCaptchaImage == null || captcha.Length == 0)
        {
            if (TaxCaptchaImage == null) await LoadTaxCaptchaAsync(portal, ct);
            Message = "Nhập mã xác nhận trong ảnh (cạnh nút Tra cứu) rồi bấm Tra cứu hồ sơ.";
            return;
        }
        List<TaxReturnListItem> items;
        try { items = await SearchAllTaxReturnsAsync(portal, from, to, captcha, ct); }
        catch (AuthenticationRequiredException)
        {
            etaxSessions.Remove(account.Id); OnPropertyChanged(nameof(EtaxSessionText)); TaxCaptchaImage = null; TaxCaptchaAnswer = "";
            throw new AuthenticationRequiredException("Phiên dịch vụ công đã hết hạn. Bấm Đăng nhập dịch vụ công, nhập mã xác nhận rồi tra cứu lại.");
        }
        finally
        {
            // Như trên web: sau mỗi lượt tìm kiếm (đúng hay sai mã) cổng làm mới ảnh mã xác nhận.
            if (etaxSessions.Get(account.Id) != null) { try { await LoadTaxCaptchaAsync(portal, CancellationToken.None); } catch (Exception ex) when (ex is InvalidDataException or HttpRequestException or AuthenticationRequiredException) { ErrorLog.Write(ex); } }
        }
        var existing = (await db.FilingsAsync(account.Id, ct)).ToDictionary(f => f.Hash);
        var checkedAt = DateTime.UtcNow; var added = 0;
        foreach (var item in items)
        {
            var key = FilingRecord.DvcKey(item.TransactionId);
            if (!existing.TryGetValue(key, out var filing)) { filing = new() { AccountId = account.Id, Hash = key }; added++; }
            ApplyPortalItem(filing, item, checkedAt);
            await db.SaveFilingAsync(filing, ct);
        }
        ShowFilings(await db.FilingsAsync(account.Id, ct));
        ProgressValue = 100;
        Message = $"Đã tra cứu {items.Count} hồ sơ nộp từ {from:dd/MM/yyyy} đến {to:dd/MM/yyyy} • {added} hồ sơ mới. Tích hồ sơ rồi bấm \"Tải tờ khai + thông báo\" để lưu tệp.";
    });
    private async Task<List<TaxReturnListItem>> SearchAllTaxReturnsAsync(GdtEtaxPortal portal, DateOnly from, DateOnly to, string captcha, CancellationToken ct)
    {
        Message = $"Đang tra cứu hồ sơ nộp từ {from:dd/MM/yyyy} đến {to:dd/MM/yyyy}…";
        var first = await portal.SearchAsync(from, to, captcha, ct);
        var rows = first.Items.ToList();
        for (var page = 2; page <= first.TotalPages; page++)
        {
            Message = $"Đang tra cứu hồ sơ nộp từ {from:dd/MM/yyyy} đến {to:dd/MM/yyyy} • trang {page}/{first.TotalPages}…";
            rows.AddRange((await portal.SearchPageAsync(from, to, page, ct)).Items);
        }
        if (rows.Count != first.TotalRecords)
            throw new InvalidDataException($"Cổng báo {first.TotalRecords} hồ sơ nhưng chỉ đọc được {rows.Count}. Chưa lưu kết quả; vui lòng tra cứu lại.");
        return rows.DistinctBy(i => i.TransactionId).ToList();
    }
    private static void ApplyPortalItem(FilingRecord filing, TaxReturnListItem item, DateTime checkedAtUtc)
    {
        filing.Source = FilingRecord.DvcSource; filing.TransactionId = item.TransactionId; filing.Code = item.FormCode;
        filing.FormName = item.FormName.Length > 0 ? item.FormName : item.Procedure;
        filing.Period = item.Period; filing.FilingKind = item.FilingKind; filing.SubmissionCount = item.SubmissionCount; filing.SupplementNumber = item.SupplementNumber;
        filing.SubmittedAt = item.SubmittedAt; filing.TaxOffice = item.TaxOffice; filing.Status = item.PortalStatus; filing.PortalHasFile = true; filing.CheckedAtUtc = checkedAtUtc;
    }

    /// <summary>Tải hồ sơ (tờ khai XML) và thông báo của các hồ sơ đã tích (chưa tích: toàn bộ hồ sơ từ dịch vụ công). Tệp đã có thì bỏ qua.</summary>
    [RelayCommand] private Task DownloadTaxReturnsAsync() => Run(async ct =>
    {
        var account = RequireAccount();
        var rows = Filings.Where(r => r.IsSelected && r.Record.Source == FilingRecord.DvcSource).ToList();
        if (rows.Count == 0)
        {
            if (Filings.Any(r => r.IsSelected && r.FromPortal)) throw new InvalidDataException("Các dòng đã tích là bản tra cứu cũ qua Thuế điện tử. Tra cứu lại trên dịch vụ công rồi tải.");
            rows = Filings.Where(r => r.Record.Source == FilingRecord.DvcSource).ToList();
            if (rows.Count == 0) throw new InvalidDataException("Chưa có hồ sơ từ dịch vụ công. Bấm \"Tra cứu hồ sơ\" trước.");
            if (!Confirm($"Chưa tích hồ sơ nào. Tải tờ khai + thông báo cho toàn bộ {rows.Count} hồ sơ từ dịch vụ công?")) return;
        }
        if (EtaxSession(account) is not { } portal) return;
        var progress = Progress(); int ok = 0, failed = 0;
        for (var i = 0; i < rows.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var row = rows[i];
            progress.Report(new($"Tải hồ sơ {row.Record.TransactionId} ({row.Record.Code} kỳ {row.Record.Period}) ({i + 1}/{rows.Count}) • thành công {ok}, lỗi {failed}", i, rows.Count));
            try { row.Note = await DownloadFilingAsync(portal, account, row.Record, ct); ok++; }
            catch (AuthenticationRequiredException)
            {
                etaxSessions.Remove(account.Id); OnPropertyChanged(nameof(EtaxSessionText)); TaxCaptchaImage = null; TaxCaptchaAnswer = "";
                row.Note = "Lỗi: phiên dịch vụ công hết hạn";
                Message = $"Đã dừng: phiên dịch vụ công hết hạn • đã tải {ok}/{rows.Count} hồ sơ. Đăng nhập, tra cứu lại tháng cần tải rồi bấm tải tiếp (tệp đã có được bỏ qua).";
                return;
            }
            catch (Exception ex) when (ex is InvalidDataException or HttpRequestException or IOException || ex is OperationCanceledException && !ct.IsCancellationRequested)
            {
                ErrorLog.Write(ex); failed++;
                row.Note = "Lỗi: " + (ex is InvalidDataException ? ex.Message : "mất kết nối cổng hoặc không ghi được tệp");
            }
            finally { row.Refresh(); await db.SaveFilingAsync(row.Record, CancellationToken.None); }
        }
        progress.Report(new("", rows.Count, rows.Count));
        UpdateFilingSummary();
        Message = $"Đã tải {ok}/{rows.Count} hồ sơ • lỗi {failed}. Tệp lưu tại {Path.Combine(settings.InvoiceRoot, account.TaxCode, "ToKhai")}. Xem cột Kết quả tải.";
    });
    private async Task<string> DownloadFilingAsync(GdtEtaxPortal portal, AccountProfile account, FilingRecord filing, CancellationToken ct)
    {
        var folder = TaxReturnFiles.Folder(settings.InvoiceRoot, account.TaxCode, filing);
        var notes = new List<string>();
        if (!File.Exists(filing.Path))
        {
            if (await portal.DownloadDossierAsync(filing.TransactionId, ct) is { } file) filing.Path = await TaxReturnFiles.StoreDossierAsync(folder, filing.TransactionId, file, account.TaxCode, ct);
            else notes.Add("cổng không trả nội dung tệp hồ sơ");
        }
        var notices = await portal.NoticesAsync(filing.TransactionId, ct);
        foreach (var notice in notices)
        {
            var doc = filing.Documents.FirstOrDefault(d => d.Kind == FilingDocument.Notice && d.Id == notice.Id);
            if (doc == null) filing.Documents.Add(doc = new() { Kind = FilingDocument.Notice, Id = notice.Id });
            doc.Title = notice.Title; doc.Date = notice.SentAt;
            if (File.Exists(doc.Path)) continue;
            if (await portal.DownloadNoticeAsync(filing.TransactionId, notice.Id, ct) is { } file) doc.Path = await TaxReturnFiles.StoreAsync(folder, "ThongBao", notice.Id, file, account.TaxCode, ct);
            else notes.Add("thiếu tệp thông báo " + notice.Title);
        }
        return notes.Count == 0 ? $"Thành công • {notices.Count} thông báo" : "Một phần: " + string.Join("; ", notes);
    }

    /// <summary>Excel trạng thái tờ khai: trạng thái ghi rõ nguồn (cổng lúc tra cứu hay người dùng nhập).</summary>
    [RelayCommand] private Task ExportTaxReturnsAsync() => Run(async ct =>
    {
        var account = RequireAccount();
        if (Filings.Count == 0) throw new InvalidDataException("Chưa có tờ khai để xuất. Bấm \"Tra cứu hồ sơ\" trước.");
        var path = SaveFile($"ToKhai_{account.TaxCode}_{DateTime.Now:yyyyMMdd_HHmmss}.xlsx", "Excel (*.xlsx)|*.xlsx"); if (path == null) return;
        await ExcelService.WriteAsync(path, Filings.Select(r => r.Record).Select(f => new
        {
            MST = account.TaxCode, MaHoSo = f.TransactionId, MaToKhai = f.Code, ToKhai = f.FormName.Length > 0 ? f.FormName : f.Code, KyTinhThue = f.Period,
            LoaiToKhai = f.FilingKind, LanNop = f.SubmissionCount, LanBoSung = f.SupplementNumber, NgayNop = f.SubmittedAt?.ToString("dd/MM/yyyy HH:mm") ?? "",
            NoiNop = f.TaxOffice, TrangThai = f.Status,
            NguonTrangThai = f.Source switch { FilingRecord.DvcSource => "Cổng dịch vụ công", FilingRecord.EtaxSource => "Cổng Thuế điện tử (bản cũ)", _ => "Người dùng nhập" },
            ThoiDiemTraCuu = f.CheckedAtUtc?.ToLocalTime().ToString("dd/MM/yyyy HH:mm") ?? "",
            ThongBao = string.Join("; ", f.Documents.Where(d => d.Kind == FilingDocument.Notice).Select(d => $"{d.Title} {d.Date:dd/MM/yyyy HH:mm}".Trim())),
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
        if (f.FromPortal) throw new InvalidDataException("Hồ sơ tra cứu từ cổng giữ mã, kỳ và trạng thái của cổng; không sửa tay. Bấm \"Tra cứu hồ sơ\" để cập nhật trạng thái.");
        f.Code = FilingCode; f.Period = FilingPeriod; f.Status = FilingStatus; await db.SaveFilingAsync(f, ct); await LoadAccount(ct); Message = "Đã lưu thông tin tờ khai.";
    });
    [RelayCommand] private Task OpenFilingAsync() => Run(ct =>
    {
        if (SelectedFiling?.Record is not { } f || !File.Exists(f.Path)) throw new InvalidDataException("Chọn tờ khai đã có tệp (hồ sơ từ cổng: bấm \"Tải tờ khai + thông báo\" trước).");
        var extension = Path.GetExtension(f.Path).ToLowerInvariant();
        if (extension == ".xml") Process.Start(new ProcessStartInfo("notepad.exe") { ArgumentList = { Path.GetFullPath(f.Path) }, UseShellExecute = false });
        else if (extension == ".pdf") OpenTrusted(Path.GetFullPath(f.Path));
        else Process.Start("explorer.exe", $"/select,\"{Path.GetFullPath(f.Path)}\"");
        return Task.CompletedTask;
    });
}
