using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Security.Cryptography;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using VnEinvoice.Application;
using VnEinvoice.Core.Abstractions;
using VnEinvoice.Core.Models;
using VnEinvoice.Core.Networking;
using VnEinvoice.Infrastructure;

namespace VnEinvoice.Desktop;

public partial class InvoiceRow(StoredInvoice invoice) : ObservableObject
{
    public StoredInvoice Invoice { get; } = invoice;
    public InvoiceDetail Detail => Invoice.Detail;
    public decimal? SubTotal => Invoice.MissingFields.Contains("TgTCThue") ? null : Detail.SubTotal;
    public decimal? TaxAmount => Invoice.MissingFields.Contains("TgTThue") ? null : Detail.TaxAmount;
    public decimal? GrandTotal => Invoice.MissingFields.Contains("TgTTTBSo") ? null : Detail.GrandTotal;
    public IEnumerable<object> ItemRows => Detail.Items.Select((item, index) => new
    {
        item.LineNumber, item.ProductName, item.Unit, item.TaxRate,
        Quantity = Invoice.MissingFields.Contains($"Items.{index}.SLuong") ? (decimal?)null : item.Quantity,
        UnitPrice = Invoice.MissingFields.Contains($"Items.{index}.DGia") ? (decimal?)null : item.UnitPrice,
        TotalAmount = Invoice.MissingFields.Contains($"Items.{index}.ThTien") ? (decimal?)null : item.TotalAmount,
        TaxAmount = Invoice.MissingFields.Contains($"Items.{index}.TThue") ? (decimal?)null : item.TaxAmount
    });
    public string Direction => Invoice.Direction == InvoiceDirection.Incoming ? "Đầu vào" : "Đầu ra";
    public string Partner => Invoice.Direction == InvoiceDirection.Incoming ? Detail.SellerName : Detail.BuyerName;
    public string Status => Detail.Status switch { InvoiceLifecycleStatus.Original => "Gốc", InvoiceLifecycleStatus.Adjusted => "Điều chỉnh", InvoiceLifecycleStatus.Replaced => "Thay thế/liên quan", InvoiceLifecycleStatus.Cancelled => "Đã hủy", _ => "Chưa xác minh" };
    public string XmlStatus => File.Exists(Detail.SourceXmlPath) ? "Đã lưu XML" : "Thiếu XML";
    public string PdfStatus => "Chưa có PDF NCC";
    [ObservableProperty] private bool isSelected;
}

public partial class PortalInvoiceRow(InvoiceMetadata invoice) : ObservableObject
{
    public const string Success = "Thành công", Existing = "Đã có XML", NoXml = "Không có XML";
    public InvoiceMetadata Invoice { get; } = invoice;
    [ObservableProperty] private int stt;
    [ObservableProperty] private bool isSelected;
    [ObservableProperty] private string status = "";
    /// <summary>Hóa đơn đã nằm trong database (tải trước đó hoặc nhập XML offline).</summary>
    public StoredInvoice? Stored { get; set; }
    public string? XmlPath { get; set; }
    public string? HtmlPath { get; set; }
    public string? PdfPath { get; set; }
    public bool Done => File.Exists(PdfPath) && (File.Exists(XmlPath) || !Invoice.HasXml);
    public string XmlMark => File.Exists(XmlPath) ? "✓" : "";
    public string PdfMark => File.Exists(PdfPath) ? "✓" : "";
    partial void OnStatusChanged(string value) { OnPropertyChanged(nameof(XmlMark)); OnPropertyChanged(nameof(PdfMark)); }
    /// <summary>Khóa giống WorkspaceDatabase (MST bán|mẫu|ký hiệu|số) để nhận ra hóa đơn đã nhập.</summary>
    public static string Key(string seller, string template, string symbol, string number) => $"{seller}|{template}|{symbol}|{number.TrimStart('0')}";
    public static string Key(InvoiceMetadata i) => Key(i.SellerTaxCode, i.InvoiceTemplate, i.InvoiceSymbol, i.InvoiceNumber);
    /// <summary>Ký hiệu/số HĐ gốc của hóa đơn thay thế/điều chỉnh; bấm để xem HĐ gốc.</summary>
    public string OriginalText => Invoice.Original is { } o ? $"{o.InvoiceSymbol}/{o.InvoiceNumber}" : "";
    public string Direction => Invoice.Direction == InvoiceDirection.Incoming ? "Mua vào" : "Bán ra";
    public string Source => Invoice.Origin == "sco-query" ? "Máy tính tiền" : "Điện tử";
    public string PartnerTaxCode => Invoice.Direction == InvoiceDirection.Incoming ? Invoice.SellerTaxCode : Invoice.BuyerTaxCode;
    public string PartnerName => Invoice.Direction == InvoiceDirection.Incoming ? Invoice.SellerName : Invoice.BuyerName;
}

public partial class MainViewModel(WorkspaceDatabase db, ExcelService excel, JobRunner jobs, AppSettings settings, GdtPortalRuntime portalRuntime) : ObservableObject
{
    private readonly GdtInvoicePortalAdapter portalAdapter = new(portalRuntime);
    public string[] Modules { get; } = ["Tổng quan", "Doanh nghiệp", "Tải hóa đơn cổng Thuế", "Hóa đơn điện tử","Nhập XML Offline", "Tờ khai thuế", "Báo cáo Excel", "Tích hợp MISA", "Công việc đang chạy", "Cài đặt"];
    public string[] Directions { get; } = ["Tất cả", "Đầu vào", "Đầu ra"];
    public string[] Statuses { get; } = ["Tất cả", "Chưa xác minh", "Gốc", "Điều chỉnh", "Thay thế/liên quan", "Đã hủy"];
    public string[] FilingStatuses { get; } = ["Chưa xác minh", "Bản nháp (người dùng)", "Đã nộp (người dùng)", "Đã chấp nhận (người dùng)", "Bị từ chối (người dùng)"];
    public ObservableCollection<AccountProfile> Accounts { get; } = [];
    public ObservableCollection<AccountProfile> AccountResults { get; } = [];
    public ObservableCollection<InvoiceRow> InvoiceRows { get; } = [];
    public string[] PeriodOptions { get; } = ["Tháng này", "Tháng trước", "Quý này", "Quý trước", "Năm nay", "Năm trước", "Tùy chọn"];
    public string[] PortalSources { get; } = ["Tất cả", "HĐ điện tử", "HĐ máy tính tiền"];
    public string[] PortalStatuses { get; } = ["Tất cả", .. GdtInvoicePortalAdapter.StatusLabels.Values];
    // Dòng giữ nguyên qua các lần lọc để không mất ô tích/trạng thái tải.
    private List<PortalInvoiceRow> portalAll = [];
    /// <summary>Điều kiện của lần Tìm kiếm gần nhất (index 0 = tất cả); null = chưa tải gì.</summary>
    private (DateTime From, DateTime To, int Direction, int Source)? portalScope;
    public ObservableCollection<BatchJob> JobRows { get; } = [];
    public ObservableCollection<FilingRecord> Filings { get; } = [];
    public ObservableCollection<MisaMapping> Mappings { get; } = [];
    public ObservableCollection<string> PdfFiles { get; } = [];
    private List<InvoiceRow> allInvoices = [];
    private List<InvoiceRow> filteredInvoices = [];
    private CancellationTokenSource? operation;
    private int page;
    [ObservableProperty] private int moduleIndex;
    [ObservableProperty] private AccountProfile? selectedAccount;
    [ObservableProperty] private AccountProfile? selectedCompany;
    [ObservableProperty] private InvoiceRow? selectedInvoice;
    [ObservableProperty] private BatchJob? selectedJob;
    [ObservableProperty] private FilingRecord? selectedFiling;
    [ObservableProperty] private string? selectedPdf;
    [ObservableProperty] private string companySearch = "";
    // Mặc định Quý trước (PeriodOptions[3]): kỳ kê khai gần nhất; dùng chung cho Tổng quan, Hóa đơn điện tử và Tải hóa đơn cổng Thuế.
    [ObservableProperty] private DateTime fromDate = PeriodRange(3)!.Value.From;
    [ObservableProperty] private DateTime toDate = PeriodRange(3)!.Value.To;
    [ObservableProperty] private int directionIndex;
    [ObservableProperty] private int statusIndex;
    [ObservableProperty] private string partnerTaxCode = "";
    [ObservableProperty] private string invoiceNumber = "";
    [ObservableProperty] private bool isBusy;
    [ObservableProperty] private string message = "Sẵn sàng • dữ liệu lưu trên máy của bạn";
    [ObservableProperty] private double progressValue;
    [ObservableProperty] private bool recursiveImport = true;
    [ObservableProperty] private bool exportSelectedOnly;
    [ObservableProperty] private string storageRoot = settings.InvoiceRoot;
    [ObservableProperty] private string pageLabel = "0 hóa đơn";
    [ObservableProperty] private string incomingCount = "0";
    [ObservableProperty] private string outgoingCount = "0";
    [ObservableProperty] private string purchaseTotal = "0";
    [ObservableProperty] private string salesTotal = "0";
    [ObservableProperty] private string reviewCount = "0";
    [ObservableProperty] private string jobSummary = "0 hoàn thành • 0 lỗi";
    [ObservableProperty] private string filingCode = "";
    [ObservableProperty] private string filingPeriod = "";
    [ObservableProperty] private string filingStatus = "Chưa xác minh";
    // Gán cả danh sách mới thay vì Add từng dòng: hàng nghìn hóa đơn chỉ phát một thông báo cho DataGrid.
    [ObservableProperty] private IReadOnlyList<PortalInvoiceRow> portalInvoices = [];
    [ObservableProperty] private string portalSummary = "Tổng số: 0";
    [ObservableProperty] private string portalTotals = "Số dòng: 0";
    [ObservableProperty] private string portalElapsed = "";
    [ObservableProperty] private string portalFilter = "";
    [ObservableProperty] private int portalSourceIndex;
    [ObservableProperty] private int portalStatusIndex;
    [ObservableProperty] private int periodIndex = 3;
    [ObservableProperty] private bool portalSelectAll;
    [ObservableProperty] private PortalInvoiceRow? selectedPortalInvoice;
    partial void OnPortalSelectAllChanged(bool value) { foreach (var row in PortalInvoices) row.IsSelected = value; }
    public bool Idle => !IsBusy;
    /// <summary>Tìm kiếm chạy nền, không khóa giao diện: vẫn lọc, tích chọn, xuất PDF được trong lúc danh sách đang về.</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Working))] private bool isSearching;
    public bool Working => IsBusy || IsSearching;
    private CancellationTokenSource? search;
    public string PortalSessionText => SelectedAccount is { } a && portalRuntime.Sessions.Get(new(a.Id, TaxPortalKind.EInvoice)).State == SessionState.Authenticated
        ? "● Đã đăng nhập HĐĐT" : "○ Chưa đăng nhập HĐĐT";
    public string ModuleTitle => Modules[Math.Clamp(ModuleIndex, 0, Modules.Length - 1)];
    public string CompanyCount => Accounts.Count.ToString();
    partial void OnIsBusyChanged(bool value) { OnPropertyChanged(nameof(Idle)); OnPropertyChanged(nameof(Working)); }
    partial void OnModuleIndexChanged(int value) => OnPropertyChanged(nameof(ModuleTitle));
    partial void OnCompanySearchChanged(string value) => FilterCompanies();
    partial void OnSelectedAccountChanged(AccountProfile? value)
    {
        // Danh sách tải từ cổng thuộc riêng doanh nghiệp trước đó; dừng lượt tìm kiếm đang chạy của doanh nghiệp cũ.
        search?.Cancel();
        portalAll = []; portalScope = null; PortalElapsed = ""; ApplyPortalFilter(); OnPropertyChanged(nameof(PortalSessionText));
        if (!IsBusy) _ = ReloadAccountAsync();
    }
    /// <summary>Lọc nhanh chỉ áp dụng khi bấm Tìm/Enter; xóa trống ô thì hiện lại tất cả.</summary>
    private string portalQuery = "";
    [RelayCommand] private void FindPortal() { portalQuery = PortalFilter.Trim(); ApplyPortalFilter(); }
    partial void OnPortalFilterChanged(string value) { if (value.Length == 0) FindPortal(); }
    partial void OnPortalSourceIndexChanged(int value) => ApplyPortalFilter();
    partial void OnPortalStatusIndexChanged(int value) => ApplyPortalFilter();
    // Đổi chiều/ngày lọc ngay trên danh sách đã tải; chỉ bấm Tìm kiếm mới tải lại từ cổng.
    partial void OnDirectionIndexChanged(int value) => ApplyPortalFilter();
    partial void OnFromDateChanged(DateTime value) => ApplyPortalFilter();
    partial void OnToDateChanged(DateTime value) => ApplyPortalFilter();
    partial void OnPeriodIndexChanged(int value) { if (PeriodRange(value) is { } r) { FromDate = r.From; ToDate = r.To; } }
    /// <summary>Khoảng ngày theo PeriodOptions; null = Tùy chọn (giữ ngày đang nhập).</summary>
    private static (DateTime From, DateTime To)? PeriodRange(int index)
    {
        var today = DateTime.Today; var month = new DateTime(today.Year, today.Month, 1);
        var quarter = new DateTime(today.Year, (today.Month - 1) / 3 * 3 + 1, 1); var year = new DateTime(today.Year, 1, 1);
        return index switch
        {
            0 => (month, today), 1 => (month.AddMonths(-1), month.AddDays(-1)), 2 => (quarter, today), 3 => (quarter.AddMonths(-3), quarter.AddDays(-1)),
            4 => (year, today), 5 => (year.AddYears(-1), year.AddDays(-1)), _ => null
        };
    }
    private void ApplyPortalFilter()
    {
        // Gõ số: khớp chính xác số HĐ hoặc MST (bỏ số 0 đầu), "12" không ra 120/312. Gõ chữ: tìm trong tên, ký hiệu.
        var text = portalQuery; var exact = text.All(char.IsAsciiDigit);
        bool Match(string value) => exact ? value.Length > 0 && value.TrimStart('0') == text.TrimStart('0') : value.Contains(text, StringComparison.CurrentCultureIgnoreCase);
        var view = portalAll.Where(r => PortalSourceIndex == 0 || (r.Invoice.Origin == "sco-query") == (PortalSourceIndex == 2))
            .Where(r => DirectionIndex == 0 || (int)r.Invoice.Direction == DirectionIndex - 1)
            .Where(r => r.Invoice.IssueDate.Date >= FromDate.Date && r.Invoice.IssueDate.Date <= ToDate.Date)
            .Where(r => PortalStatusIndex <= 0 || r.Invoice.StatusText == PortalStatuses[PortalStatusIndex])
            .Where(r => text.Length == 0 || Match(r.Invoice.SellerTaxCode) || Match(r.Invoice.BuyerTaxCode) || Match(r.Invoice.SellerName) || Match(r.Invoice.BuyerName) || Match(r.Invoice.InvoiceSymbol) || Match(r.Invoice.InvoiceNumber)).ToList();
        for (var n = 0; n < view.Count; n++) view[n].Stt = n + 1;
        PortalInvoices = view;
        var rows = view.Select(r => r.Invoice).ToList();
        var valid = rows.Where(i => i.Status != InvoiceLifecycleStatus.Cancelled).ToList();
        PortalSummary = $"Tổng số: {rows.Count}      Hợp lệ: {valid.Count}      Hủy: {rows.Count - valid.Count}      Tổng giá trị: {valid.Sum(i => i.TotalAmount):N0}";
        if (portalScope is { } s && (FromDate.Date < s.From || ToDate.Date > s.To || s.Direction != 0 && s.Direction != DirectionIndex || s.Source != 0 && s.Source != PortalSourceIndex))
            PortalSummary += "      ⚠ Bộ lọc vượt phần đã tải (ngày/chiều/loại HĐ) — bấm Tìm kiếm để tải thêm";
        PortalTotals = $"Số dòng: {rows.Count}    Tiền chưa thuế: {rows.Sum(i => i.SubTotal):N0}    CKTM: {rows.Sum(i => i.TradeDiscount):N0}    Phí: {rows.Sum(i => i.FeeAmount):N0}    Thuế: {rows.Sum(i => i.TaxAmount):N0}    Thanh toán: {rows.Sum(i => i.TotalAmount):N0}";
    }
    partial void OnSelectedFilingChanged(FilingRecord? value)
    {
        FilingCode = value?.Code ?? ""; FilingPeriod = value?.Period ?? ""; FilingStatus = value?.Status ?? "Chưa xác minh";
    }
    public Task InitializeAsync() => Run(async ct => { await ReloadAccounts(ct); await LoadAccount(ct); });
    private async Task ReloadAccountAsync() => await Run(LoadAccount);
    private async Task ReloadAccounts(CancellationToken ct)
    {
        var id = SelectedAccount?.Id; var accounts = await db.AccountsAsync(ct);
        Accounts.Clear(); foreach (var a in accounts) Accounts.Add(a);
        SelectedAccount = Accounts.FirstOrDefault(a => a.Id == id) ?? Accounts.FirstOrDefault();
        FilterCompanies(); OnPropertyChanged(nameof(CompanyCount));
    }
    private void FilterCompanies()
    {
        AccountResults.Clear(); foreach (var a in Accounts.Where(a => a.TaxCode.Contains(CompanySearch, StringComparison.OrdinalIgnoreCase) || a.BusinessName.Contains(CompanySearch, StringComparison.CurrentCultureIgnoreCase))) AccountResults.Add(a);
    }
    private async Task LoadAccount(CancellationToken ct)
    {
        allInvoices = SelectedAccount == null ? [] : (await db.InvoicesAsync(SelectedAccount.Id, ct)).Select(i => new InvoiceRow(i)).ToList();
        Filings.Clear(); Mappings.Clear();
        if (SelectedAccount != null)
        {
            foreach (var f in await db.FilingsAsync(SelectedAccount.Id, ct)) Filings.Add(f);
            foreach (var m in await db.MappingsAsync(SelectedAccount.Id)) Mappings.Add(m);
        }
        await LoadJobs(ct); Filter();
    }
    private async Task LoadJobs(CancellationToken ct)
    {
        var currentId = SelectedJob?.Id;
        JobRows.Clear();
        foreach (var job in (await db.JobsAsync(ct)).Where(j => SelectedAccount == null || j.AccountId == SelectedAccount.Id)) JobRows.Add(job);
        SelectedJob = JobRows.FirstOrDefault(j => j.Id == currentId) ?? JobRows.FirstOrDefault();
        var inPeriod = JobRows.Where(j => j.CreatedUtc.ToLocalTime().Date >= FromDate.Date && j.CreatedUtc.ToLocalTime().Date <= ToDate.Date).ToList();
        JobSummary = $"{inPeriod.Count(j => j.Status == SyncJobStatus.Completed)} hoàn thành • {inPeriod.Count(j => j.Status is SyncJobStatus.Failed or SyncJobStatus.PartiallyCompleted)} lỗi";
    }
    private AccountProfile RequireAccount() => SelectedAccount ?? throw new InvalidDataException("Vui lòng tạo/chọn doanh nghiệp trước.");
    private IProgress<JobProgress> Progress() => new Progress<JobProgress>(p => { Message = p.Message; ProgressValue = p.Total == 0 ? 0 : p.Current * 100.0 / p.Total; });
    private async Task Run(Func<CancellationToken, Task> action)
    {
        if (IsBusy) return;
        IsBusy = true; ProgressValue = 0; operation = new();
        try { await action(operation.Token); }
        catch (OperationCanceledException) when (operation.IsCancellationRequested) { Message = "Đã hủy. Dữ liệu hoàn thành đã được giữ lại."; }
        catch (Exception ex) { ShowError(ex); }
        finally { operation.Dispose(); operation = null; IsBusy = false; }
    }
    private void ShowError(Exception ex)
    {
        ErrorLog.Write(ex);
        Message = ex switch
        {
            InvalidDataException or DownloadException or AuthenticationRequiredException or CircuitOpenException => ex.Message,
            // Hết thời gian chờ cổng cũng là OperationCanceledException; trước đây bị báo nhầm thành "Đã hủy".
            OperationCanceledException or System.Net.Http.HttpRequestException => "Cổng Thuế không phản hồi hoặc mất kết nối. Kiểm tra mạng rồi thử lại sau ít phút.",
            UnauthorizedAccessException => "Không có quyền ghi vào thư mục đã chọn (hoặc Windows chặn thư mục này). Chọn thư mục khác, ví dụ Documents hoặc Downloads.",
            IOException => "Không ghi được file: file đang mở trong Excel/ứng dụng khác hoặc ổ đĩa đầy. Đóng file rồi thử lại.",
            _ => "Thao tác không thành công. Kiểm tra định dạng file, file đang mở và quyền truy cập."
        };
        System.Windows.MessageBox.Show(Message, "VN E-Invoice", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Warning);
    }
    [RelayCommand] private void Cancel() { operation?.Cancel(); search?.Cancel(); }
    [RelayCommand] private Task RefreshAsync() => Run(async ct => { await ReloadAccounts(ct); await LoadAccount(ct); Message = "Đã cập nhật dữ liệu."; });
    [RelayCommand] private void Filter()
    {
        if (FromDate.Date > ToDate.Date) { Message = "Ngày bắt đầu phải trước ngày kết thúc."; return; }
        filteredInvoices = allInvoices.Where(r => r.Detail.IssueDate >= FromDate.Date && r.Detail.IssueDate <= ToDate.Date
            && (DirectionIndex == 0 || (int)r.Invoice.Direction == DirectionIndex - 1)
            && (StatusIndex == 0 || r.Status == Statuses[StatusIndex])
            && (r.Detail.SellerTaxCode.Contains(PartnerTaxCode.Trim()) || r.Detail.BuyerTaxCode.Contains(PartnerTaxCode.Trim()))
            && r.Detail.InvoiceNumber.Contains(InvoiceNumber.Trim())).ToList();
        page = 0; ShowPage();
        IncomingCount = filteredInvoices.Count(r => r.Invoice.Direction == InvoiceDirection.Incoming).ToString();
        OutgoingCount = filteredInvoices.Count(r => r.Invoice.Direction == InvoiceDirection.Outgoing).ToString();
        PurchaseTotal = filteredInvoices.Where(r => r.Invoice.Direction == InvoiceDirection.Incoming).Sum(r => r.Detail.GrandTotal).ToString("N0");
        SalesTotal = filteredInvoices.Where(r => r.Invoice.Direction == InvoiceDirection.Outgoing).Sum(r => r.Detail.GrandTotal).ToString("N0");
        ReviewCount = filteredInvoices.Count(r => !r.Invoice.IncludedInTotals).ToString();
    }
    private void ShowPage()
    {
        InvoiceRows.Clear(); foreach (var r in filteredInvoices.Skip(page * 100).Take(100)) InvoiceRows.Add(r);
        PageLabel = $"{filteredInvoices.Count} hóa đơn • Trang {page + 1}/{Math.Max(1, (filteredInvoices.Count + 99) / 100)} • 100 dòng/trang";
    }
    [RelayCommand] private void PreviousPage() { if (page > 0) { page--; ShowPage(); } }
    [RelayCommand] private void NextPage() { if ((page + 1) * 100 < filteredInvoices.Count) { page++; ShowPage(); } }
    [RelayCommand] private void SelectAll() { foreach (var r in filteredInvoices) r.IsSelected = true; }
    [RelayCommand] private void ClearSelection() { foreach (var r in allInvoices) r.IsSelected = false; }
    [RelayCommand] private void Period(string period)
    {
        var today = DateTime.Today; FromDate = period switch { "month" => new(today.Year, today.Month, 1), "quarter" => new(today.Year, (today.Month - 1) / 3 * 3 + 1, 1), _ => new(today.Year, 1, 1) }; ToDate = today; Filter();
    }
    [RelayCommand] private Task AddCompanyAsync() => EditCompany(null);
    [RelayCommand] private Task PortalLoginAsync() => Run(ct => { LoginPortal(RequireAccount()); return Task.CompletedTask; });
    /// <summary>Mở hộp thoại CAPTCHA, đăng nhập bằng mật khẩu đã lưu của doanh nghiệp. Trả về false nếu người dùng hủy.</summary>
    private bool LoginPortal(AccountProfile account)
    {
        if (string.IsNullOrEmpty(account.Credentials.FirstOrDefault(c => c.Portal == TaxPortalKind.EInvoice)?.EncryptedPassword))
            throw new InvalidDataException($"{account.BusinessName} chưa lưu mật khẩu HĐĐT. Vào Doanh nghiệp → Sửa để nhập mật khẩu.");
        var identity = account.IdentityCode;
        using var login = new CaptchaLoginViewModel(new GdtCompanyLoginPortal(portalRuntime, account.Id), account);
        var ok = new CaptchaDialog(login) { Owner = System.Windows.Application.Current.MainWindow }.ShowDialog() == true;
        // HKD: lưu số định danh vừa lấy từ cổng để nhập XML offline cũng nhận đúng; lỗi chỉ ghi log, lần đăng nhập sau sẽ lưu lại.
        if (ok && account.IdentityCode != identity) db.SaveAccountsAsync([account], CancellationToken.None).ContinueWith(t => ErrorLog.Write(t.Exception!), TaskContinuationOptions.OnlyOnFaulted);
        OnPropertyChanged(nameof(PortalSessionText));
        Message = ok ? $"Đã đăng nhập HĐĐT: {account.BusinessName}." : "Chưa đăng nhập HĐĐT.";
        return ok;
    }
    /// <summary>
    /// Tìm kiếm chỉ lấy danh sách (không tải XML/PDF) và chạy nền: kết quả hiện dần, giao diện vẫn dùng được.
    /// Bấm lại khi đang chạy thì dừng lượt cũ, chạy theo điều kiện mới; Hủy tác vụ thì giữ phần đã tải.
    /// </summary>
    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task LoadPortalInvoicesAsync()
    {
        search?.Cancel();
        using var cts = new CancellationTokenSource(); search = cts;
        IsSearching = true; ProgressValue = 0;
        try { await SearchPortalAsync(cts.Token); }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            if (search == cts) Message = $"Đã dừng tìm kiếm • giữ {portalAll.Count} hóa đơn đã tải, chưa đủ kỳ đã chọn.";
        }
        catch (Exception ex) { if (search == cts) ShowError(ex); }
        finally { if (search == cts) search = null; IsSearching = search != null; }
    }
    private async Task SearchPortalAsync(CancellationToken ct)
    {
        var account = RequireAccount();
        // Chốt điều kiện lúc bấm: người dùng có thể đổi ngày/bộ lọc trong khi danh sách đang về.
        DateTime from = FromDate.Date, to = ToDate.Date;
        if (from > to) throw new InvalidDataException("Ngày bắt đầu phải trước ngày kết thúc.");
        if (!EnsurePortalSession(account)) return;
        InvoiceDirection[] directions = DirectionIndex switch { 1 => [InvoiceDirection.Incoming], 2 => [InvoiceDirection.Outgoing], _ => [InvoiceDirection.Incoming, InvoiceDirection.Outgoing] };
        string[]? origins = PortalSourceIndex switch { 1 => [GdtInvoicePortalAdapter.Electronic], 2 => [GdtInvoicePortalAdapter.CashRegister], _ => null };
        // Hóa đơn đã có trong database (tải trước hoặc nhập XML offline) không cần tải lại XML.
        var stored = allInvoices.Select(r => r.Invoice).GroupBy(i => PortalInvoiceRow.Key(i.Detail.SellerTaxCode, i.Detail.InvoiceTemplate, i.Detail.InvoiceSymbol, i.Detail.InvoiceNumber)).ToDictionary(g => g.Key, g => g.First());
        PortalInvoiceRow NewRow(InvoiceMetadata i)
        {
            var row = new PortalInvoiceRow(i);
            if (PdfPathFor(account, i) is var pdf && File.Exists(pdf)) row.PdfPath = pdf;
            if (stored.TryGetValue(PortalInvoiceRow.Key(i), out var s)) { row.Stored = s; row.XmlPath = s.Detail.SourceXmlPath; row.Status = PortalInvoiceRow.Existing; }
            else if (!i.HasXml) row.Status = PortalInvoiceRow.NoXml;
            return row;
        }
        // Hóa đơn hiện ngay từng trang như trang web, không chờ cả phần. Số phần do adapter báo đầu lượt
        // (tháng HĐ điện tử + kỳ 10 ngày HĐ máy tính tiền, kỳ đã tải gần đây được dùng lại không cần CAPTCHA).
        var parts = 0; var captchaParts = 0;
        var rows = new List<PortalInvoiceRow>(); var done = 0; var clock = Stopwatch.StartNew(); var shownAt = -1000L; var unshown = false;
        var progress = new Progress<InvoiceSearchProgress>(p =>
        {
            if (ct.IsCancellationRequested) return; // lượt đã bị thay hoặc đã đổi doanh nghiệp
            parts += p.PlannedParts; captchaParts += p.CaptchaParts;
            if (p.PartLoaded) done++;
            ProgressValue = parts == 0 ? 0 : done * 100.0 / parts;
            if (p.Found.Count > 0) { rows.AddRange(p.Found.Select(NewRow)); unshown = true; }
            // Vẽ lại bảng tối đa 1 lần/giây (mỗi lần vẽ lại DataGrid cuộn về đầu); hóa đơn đầu tiên hiện ngay.
            if (unshown && (p.PartLoaded || clock.ElapsedMilliseconds - shownAt >= 1000)) { ShowPortalRows(rows); shownAt = clock.ElapsedMilliseconds; unshown = false; }
            Message = $"Đang tải {done}/{parts} phần (tháng HĐ điện tử, kỳ 10 ngày HĐ máy tính tiền), mới nhất trước • đã có {rows.Count} hóa đơn"
                + (captchaParts > 0 ? $" • HĐ máy tính tiền: {captchaParts} kỳ cần nhập CAPTCHA" : "") + " • vẫn lọc, tích chọn, xuất PDF được";
        });
        var captcha = CashRegisterCaptcha(account);
        // Hai chiều cùng chạy; số request đồng thời do Limiter của runtime giới hạn.
        Task<InvoiceSearchResult[]> Search() => Task.WhenAll(directions.Select(d => portalAdapter.SearchAsync(account.Id, DateOnly.FromDateTime(from), DateOnly.FromDateTime(to), d, ct, progress, origins, captcha)));
        portalAll = []; portalScope = (from, to, DirectionIndex, PortalSourceIndex); ApplyPortalFilter(); PortalSelectAll = false;
        InvoiceSearchResult[] results;
        try { results = await Search(); }
        // Phiên hết hạn giữa chừng: hỏi CAPTCHA rồi tải lại từ đầu; bỏ phần đã hiện để không cộng trùng (kỳ HĐ máy tính tiền đã xong được dùng lại).
        catch (AuthenticationRequiredException) { if (!LoginPortal(account)) return; rows.Clear(); done = 0; parts = 0; captchaParts = 0; results = await Search(); }
        var skipped = directions.Zip(results).SelectMany(p => p.Second.Skipped.Select(part => (p.First == InvoiceDirection.Incoming ? "mua vào " : "bán ra ") + part)).ToList();
        ShowPortalRows(rows); PortalElapsed = clock.Elapsed.ToString(@"mm\:ss\.ff");
        var count = portalAll.Count;
        if (skipped.Count == 0) { Message = $"Đã tải đủ {count} hóa đơn của {account.BusinessName} từ {from:dd/MM/yyyy} đến {to:dd/MM/yyyy}."; return; }
        // Bỏ qua CAPTCHA có thể làm hàng chục kỳ bị thiếu: gộp thành một dòng thay vì liệt kê từng kỳ.
        var noCaptcha = skipped.Count(s => s.Contains(GdtInvoicePortalAdapter.NoCaptchaNote)); var failed = skipped.Where(s => !s.Contains(GdtInvoicePortalAdapter.NoCaptchaNote)).ToList();
        Message = $"Đã tải {count} hóa đơn nhưng CHƯA ĐỦ."
            + (failed.Count > 0 ? $" Cổng Thuế quá tải/không phản hồi ở: {string.Join(", ", failed)}. Bấm Tìm kiếm để thử lại (cổng thường chậm giờ cao điểm; kỳ HĐ máy tính tiền đã tải đủ được dùng lại, không phải nhập lại CAPTCHA)." : "")
            + (noCaptcha > 0 ? $" {noCaptcha} kỳ HĐ máy tính tiền chưa tra vì đã bỏ qua CAPTCHA. Nếu doanh nghiệp không có HĐ máy tính tiền, chọn Loại HĐ = HĐ điện tử để không phải nhập CAPTCHA." : "");
        System.Windows.MessageBox.Show(Message, "VN E-Invoice", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Warning);
    }
    private readonly CaptchaOcrService captchaOcr = new();
    /// <summary>
    /// Hỏi CAPTCHA tra cứu HĐ máy tính tiền: hai chiều chạy song song nhưng chỉ mở một hộp thoại mỗi lúc, lần lượt theo thứ tự yêu cầu.
    /// Adapter cho người dùng nhập mã kế tiếp trong lúc request trước đang chạy. Bỏ qua một lần thì bỏ qua cả lượt tìm (cả hai chiều).
    /// </summary>
    private SearchCaptchaSolver CashRegisterCaptcha(AccountProfile account)
    {
        var gate = new SemaphoreSlim(1, 1); var declined = false; var answered = 0;
        var remaining = new System.Collections.Concurrent.ConcurrentDictionary<InvoiceDirection, int>();
        return async (request, ct) =>
        {
            remaining[request.Direction] = request.Remaining;
            await gate.WaitAsync(ct);
            try
            {
                if (declined) return null;
                var answer = await System.Windows.Application.Current.Dispatcher.InvokeAsync(() =>
                {
                    var vm = new SearchCaptchaViewModel(request, $"{account.BusinessName} • MST {account.TaxCode}", remaining.Values.Sum(), answered, captchaOcr);
                    var dialog = new SearchCaptchaDialog(vm) { Owner = System.Windows.Application.Current.MainWindow };
                    // Dừng tìm kiếm (Hủy tác vụ, đổi doanh nghiệp, bấm Tìm kiếm lại) thì đóng hộp thoại đang mở.
                    using var stop = ct.Register(() => dialog.Dispatcher.BeginInvoke(() => { if (dialog.IsVisible) dialog.Close(); }));
                    return dialog.ShowDialog() == true ? vm.Answer : null;
                });
                ct.ThrowIfCancellationRequested();
                if (answer == null) declined = true; else answered++;
                return answer;
            }
            finally { gate.Release(); }
        };
    }
    /// <summary>DistinctBy: chặn trùng nếu một phần được báo lại sau khi đăng nhập lại giữa chừng.</summary>
    private void ShowPortalRows(IEnumerable<PortalInvoiceRow> rows)
    {
        portalAll = rows.DistinctBy(r => r.Invoice.Id).OrderBy(r => r.Invoice.IssueDate).ThenBy(r => r.Invoice.Direction).ThenBy(r => r.Invoice.InvoiceSymbol)
            .ThenBy(r => r.Invoice.InvoiceNumber.Length).ThenBy(r => r.Invoice.InvoiceNumber, StringComparer.Ordinal).ToList();
        ApplyPortalFilter();
    }
    private bool EnsurePortalSession(AccountProfile account) => portalRuntime.Sessions.Get(new(account.Id, TaxPortalKind.EInvoice)).State == SessionState.Authenticated || LoginPortal(account);
    /// <summary>Các dòng đã tích; chưa tích dòng nào thì hỏi để dùng toàn bộ danh sách đang hiển thị. Null = người dùng không đồng ý.</summary>
    private List<PortalInvoiceRow>? SelectedOrAllPortalRows(string what)
    {
        var rows = PortalInvoices.Where(r => r.IsSelected).ToList();
        if (rows.Count > 0) return rows;
        if (PortalInvoices.Count == 0) throw new InvalidDataException("Chưa có hóa đơn. Bấm Tìm kiếm trước.");
        return Confirm($"Chưa tích hóa đơn nào. {what} cho toàn bộ {PortalInvoices.Count} hóa đơn đang hiển thị?") ? PortalInvoices.ToList() : null;
    }
    [RelayCommand] private Task DownloadPortalDetailsAsync() => Run(async ct =>
    {
        var account = RequireAccount();
        if (SelectedOrAllPortalRows("Tải XML + PDF") is { } rows) await DownloadDetailsAsync(account, rows, ct);
    });
    /// <summary>Xuất PDF các hóa đơn đã tích ra thư mục người dùng chọn; PDF còn thiếu được tạo trước (không tải XML).</summary>
    [RelayCommand] private Task ExportPortalPdfsAsync() => Run(async ct =>
    {
        var account = RequireAccount();
        if (SelectedOrAllPortalRows("Xuất PDF") is not { } rows) return;
        // Mặc định gom vào một thư mục mang tên công ty bên trong nơi lưu đã chọn (nhớ cho lần sau).
        var company = string.Concat((account.BusinessName.Trim() is { Length: > 0 } name ? name : account.TaxCode).Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)).TrimEnd('.', ' ');
        var dialog = new OpenFolderDialog { Title = $"Chọn nơi lưu — PDF của {rows.Count} hóa đơn sẽ nằm trong thư mục \"{company}\"", InitialDirectory = Directory.Exists(settings.ExportRoot) ? settings.ExportRoot : "" };
        if (dialog.ShowDialog() != true) return;
        var target = string.Equals(Path.GetFileName(dialog.FolderName.TrimEnd(Path.DirectorySeparatorChar)), company, StringComparison.OrdinalIgnoreCase) ? dialog.FolderName : Path.Combine(dialog.FolderName, company);
        settings.ExportRoot = target == dialog.FolderName ? Path.GetDirectoryName(target) ?? target : dialog.FolderName; settings.Save();
        Directory.CreateDirectory(target);
        await DownloadDetailsAsync(account, rows, ct, includeXml: false);
        var ready = rows.Where(r => File.Exists(r.PdfPath)).ToList(); var copied = 0;
        foreach (var row in ready)
        {
            ct.ThrowIfCancellationRequested();
            var file = Path.Combine(target, Path.GetFileName(row.PdfPath)!);
            if (File.Exists(file)) continue; // không ghi đè file đã có trong thư mục đích
            File.Copy(row.PdfPath!, file); copied++;
        }
        Message = $"Đã xuất {copied} PDF vào {target}"
            + (ready.Count > copied ? $" • {ready.Count - copied} file đã có sẵn, không ghi đè" : "")
            + (rows.Count > ready.Count ? $" • {rows.Count - ready.Count} hóa đơn chưa có PDF, xem cột Trạng thái" : "") + ".";
        if (ready.Count > 0) OfferOpenFolder(target);
    });
    /// <summary>Tên theo MST người bán + mẫu + ký hiệu + số: hóa đơn mua vào của hai nhà cung cấp có thể trùng ký hiệu/số.</summary>
    private string PdfPathFor(AccountProfile account, InvoiceMetadata d) => Path.Combine(settings.InvoiceRoot, account.TaxCode, d.IssueDate.ToString("yyyy"), d.IssueDate.ToString("MM"), d.Direction.ToString(), "PDF",
        string.Concat($"{d.SellerTaxCode}_{d.InvoiceTemplate}{d.InvoiceSymbol}_{d.InvoiceNumber}".Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)) + ".pdf");
    [RelayCommand] private Task DownloadPortalInvoiceAsync() => Run(async ct => { if (SelectedPortalInvoice is { } row) await DownloadDetailsAsync(RequireAccount(), [row], ct); });
    [RelayCommand] private Task ViewPortalInvoiceAsync() => Run(ct => SelectedPortalInvoice is { } row ? ViewPortalRowAsync(row, ct) : Task.CompletedTask);
    /// <summary>Bấm mã HĐ gốc: HĐ gốc đã có trong danh sách thì dùng lại dòng đó (PDF có sẵn), ngoài kỳ đã tìm thì tải bản in theo ký hiệu/số gốc.</summary>
    [RelayCommand] private Task ViewOriginalInvoiceAsync(PortalInvoiceRow? row) => Run(ct => row?.Invoice.Original is { } original
        ? ViewPortalRowAsync(portalAll.FirstOrDefault(r => PortalInvoiceRow.Key(r.Invoice) == PortalInvoiceRow.Key(original)) ?? new PortalInvoiceRow(original), ct) : Task.CompletedTask);
    private async Task ViewPortalRowAsync(PortalInvoiceRow row, CancellationToken ct)
    {
        if (!File.Exists(row.PdfPath)) await DownloadDetailsAsync(RequireAccount(), [row], ct, includeXml: false);
        if ((File.Exists(row.PdfPath) ? row.PdfPath : row.HtmlPath) is { } path && File.Exists(path)) OpenTrusted(path);
        else throw new InvalidDataException(row.Status.Length > 0 ? row.Status : "Chưa tạo được PDF cho hóa đơn này.");
    }
    [RelayCommand] private void OpenPortalXml()
    {
        if (SelectedPortalInvoice?.XmlPath is { } path && File.Exists(path)) Process.Start(new ProcessStartInfo("notepad.exe") { ArgumentList = { path }, UseShellExecute = false });
        else Message = "Hóa đơn chưa có XML (cổng không có hồ sơ gốc hoặc chưa Tải chi tiết).";
    }
    [RelayCommand] private void OpenPortalFolder()
    {
        if (new[] { SelectedPortalInvoice?.PdfPath, SelectedPortalInvoice?.HtmlPath, SelectedPortalInvoice?.XmlPath }.FirstOrDefault(File.Exists) is { } path) Process.Start("explorer.exe", $"/select,\"{path}\"");
        else Message = "Hóa đơn chưa có file. Bấm Tải chi tiết trước.";
    }
    /// <summary>Tải XML (invoice.zip) và PDF theo mẫu "In hóa đơn" của cổng; lỗi từng hóa đơn không dừng cả lượt.</summary>
    private async Task DownloadDetailsAsync(AccountProfile account, IReadOnlyList<PortalInvoiceRow> rows, CancellationToken ct, bool includeXml = true)
    {
        var what = includeXml ? "XML+PDF" : "PDF";
        if (rows.Any(r => includeXml ? !r.Done : !File.Exists(r.PdfPath)) && !EnsurePortalSession(account)) return;
        try
        {
            for (var n = 0; n < rows.Count; n++)
            {
                ct.ThrowIfCancellationRequested();
                var row = rows[n];
                ProgressValue = n * 100.0 / rows.Count;
                Message = $"Tải {what}: {n * 100 / rows.Count}% • hóa đơn {row.Invoice.InvoiceSymbol}/{row.Invoice.InvoiceNumber} ({n + 1}/{rows.Count}) • Thành công: {rows.Count(r => r.Status.StartsWith(PortalInvoiceRow.Success, StringComparison.Ordinal))} • Không có XML: {rows.Count(r => !r.Invoice.HasXml)}";
                for (var attempt = 0; ; attempt++)
                {
                    try { await DownloadDetailAsync(account, row, ct, includeXml); break; }
                    // Phiên hết hạn giữa chừng: hỏi CAPTCHA rồi tải tiếp từ đúng hóa đơn này.
                    catch (AuthenticationRequiredException) when (attempt == 0) { if (!LoginPortal(account)) { row.Status = "Lỗi: chưa đăng nhập lại HĐĐT"; return; } }
                    catch (Exception ex) when (ex is DownloadException or System.Net.Http.HttpRequestException or InvalidDataException or AuthenticationRequiredException or IOException || ex is OperationCanceledException && !ct.IsCancellationRequested)
                    {
                        ErrorLog.Write(ex);
                        row.Status = "Lỗi: " + (ex is System.Net.Http.HttpRequestException ? "không kết nối được cổng Thuế" : ex is OperationCanceledException ? "quá thời gian chờ" : ex.Message);
                        break;
                    }
                }
            }
        }
        finally
        {
            Message = $"Tải {what} xong {rows.Count} hóa đơn • Thành công: {rows.Count(r => r.Status.StartsWith(PortalInvoiceRow.Success, StringComparison.Ordinal))} • Không có XML: {rows.Count(r => !r.Invoice.HasXml)} • Lỗi: {rows.Count(r => r.Status.StartsWith("Lỗi", StringComparison.Ordinal))}. File lưu tại {settings.InvoiceRoot}.";
            await LoadAccount(CancellationToken.None); // hóa đơn mới hiện ở Hóa đơn điện tử / Báo cáo Excel
        }
    }
    private async Task DownloadDetailAsync(AccountProfile account, PortalInvoiceRow row, CancellationToken ct, bool includeXml)
    {
        if (includeXml ? row.Done : File.Exists(row.PdfPath)) return;
        row.Status = "Đang tải…";
        var d = row.Invoice; var note = "";
        var folder = Path.Combine(settings.InvoiceRoot, account.TaxCode, d.IssueDate.ToString("yyyy"), d.IssueDate.ToString("MM"), d.Direction.ToString());
        // 1. XML gốc, chỉ khi cổng có hồ sơ gốc; nhập như XML offline để dùng cho báo cáo/MISA.
        if (includeXml && row.Stored == null && d.HasXml && !File.Exists(row.XmlPath))
        {
            using var xml = new MemoryStream();
            await using (var stream = await portalAdapter.DownloadXmlAsync(account.Id, d.Id, ct)) await stream.CopyToAsync(xml, ct);
            var bytes = xml.ToArray();
            try { row.Stored = await jobs.ImportXmlAsync(bytes, account, ct); }
            catch (InvalidDataException ex)
            {
                // Vẫn giữ XML gốc từ cổng khi phần mềm chưa đọc được (vd ngoại tệ, schema mới).
                row.XmlPath = await FileStorage.StoreImmutableAsync(bytes, Path.Combine(folder, "XML"), Convert.ToHexString(SHA256.HashData(bytes)) + ".xml", ct);
                note = " • XML chưa nhập được: " + ex.Message;
            }
        }
        if (row.Stored != null) row.XmlPath = row.Stored.Detail.SourceXmlPath;
        // 2. PDF: dựng lại bản "In hóa đơn" của cổng từ API chi tiết rồi in bằng Edge.
        var pdf = PdfPathFor(account, d);
        if (!File.Exists(pdf))
        {
            string html;
            using (var detail = await portalAdapter.GetDetailAsync(account.Id, d.Id, ct))
            {
                // Giữ nguyên dữ liệu /invoices/detail làm nguồn của bản in (đối chiếu, in lại không cần gọi cổng).
                Directory.CreateDirectory(Path.GetDirectoryName(pdf)!);
                await File.WriteAllTextAsync(Path.ChangeExtension(pdf, ".json"), detail.RootElement.GetRawText(), ct);
                html = PortalInvoicePrinter.RenderHtml(detail.RootElement, await PrintAssetAsync(account, "viewinvoice-bg.jpg", ct), await PrintAssetAsync(account, "sign-check.jpg", ct), DateTime.Now);
            }
            try { await PortalInvoicePrinter.PrintPdfAsync(html, pdf, Path.Combine(AppSettings.DataRoot, "print"), ct); }
            catch (InvalidDataException ex)
            {
                // Không in được PDF (vd thiếu Edge): giữ bản HTML cùng mẫu để mở và In → Lưu PDF.
                Directory.CreateDirectory(Path.GetDirectoryName(pdf)!);
                row.HtmlPath = Path.ChangeExtension(pdf, ".html");
                await File.WriteAllTextAsync(row.HtmlPath, html, ct);
                row.Status = "Lỗi PDF: " + ex.Message + note;
                return;
            }
        }
        row.PdfPath = pdf;
        row.Status = PortalInvoiceRow.Success + note;
    }
    /// <summary>Ảnh nền/ô ký của mẫu in, tải một lần từ cổng rồi dùng lại; lỗi thì in không có ảnh.</summary>
    private async Task<string?> PrintAssetAsync(AccountProfile account, string name, CancellationToken ct)
    {
        var path = Path.Combine(AppSettings.DataRoot, "print", name);
        try
        {
            if (!File.Exists(path)) { var bytes = await portalAdapter.GetPrintAssetAsync(account.Id, name, ct); Directory.CreateDirectory(Path.GetDirectoryName(path)!); await File.WriteAllBytesAsync(path, bytes, ct); }
            return "data:image/jpeg;base64," + Convert.ToBase64String(await File.ReadAllBytesAsync(path, ct));
        }
        catch (Exception ex) when (ex is DownloadException or System.Net.Http.HttpRequestException or IOException) { ErrorLog.Write(ex); return null; }
    }
    [RelayCommand] private Task ExportPortalInvoicesAsync() => Run(async ct =>
    {
        if (PortalInvoices.Count == 0) throw new InvalidDataException("Chưa có hóa đơn để xuất. Bấm Tìm kiếm trước.");
        var path = SaveFile($"DanhSachHoaDon_{RequireAccount().TaxCode}_{FromDate:yyyyMMdd}-{ToDate:yyyyMMdd}.xlsx", "Excel (*.xlsx)|*.xlsx"); if (path == null) return;
        await ExcelService.WriteAsync(path, PortalInvoices.Select(r => new
        {
            STT = r.Stt, Loai = r.Direction, Nguon = r.Source, MauSo = r.Invoice.InvoiceTemplate, KyHieu = r.Invoice.InvoiceSymbol, SoHoaDon = r.Invoice.InvoiceNumber, NgayLap = r.Invoice.IssueDate,
            MaSoThue = r.PartnerTaxCode, TenDoiTuong = r.PartnerName, TienChuaThue = r.Invoice.SubTotal, TienCKTM = r.Invoice.TradeDiscount, TienPhi = r.Invoice.FeeAmount,
            TienThue = r.Invoice.TaxAmount, TienThanhToan = r.Invoice.TotalAmount, TrangThaiHoaDon = r.Invoice.StatusText, KetQuaKiemTra = r.Invoice.ProcessingText, TrangThaiTai = r.Status
        }).ToArray(), ct);
        Message = $"Đã xuất {PortalInvoices.Count} hóa đơn ra {path}";
        OfferOpenFolder(Path.GetDirectoryName(path)!, path);
    });
    /// <summary>So sánh các HĐ thay thế/điều chỉnh đang hiển thị với HĐ gốc; HĐ gốc tìm trong toàn bộ danh sách đã tải, không phụ thuộc bộ lọc.</summary>
    [RelayCommand] private Task ExportAdjustmentsAsync() => Run(async ct =>
    {
        var changed = PortalInvoices.Where(r => r.Invoice.Original != null).ToList();
        if (changed.Count == 0) throw new InvalidDataException("Danh sách đang hiển thị không có hóa đơn thay thế/điều chỉnh. Bấm Tìm kiếm, chọn Trạng thái = Hóa đơn điều chỉnh, Hóa đơn thay thế hoặc Tất cả rồi xuất lại.");
        var path = SaveFile($"SoSanhHDDieuChinh_{RequireAccount().TaxCode}_{FromDate:yyyyMMdd}-{ToDate:yyyyMMdd}.xlsx", "Excel (*.xlsx)|*.xlsx"); if (path == null) return;
        var loaded = portalAll.ToLookup(r => PortalInvoiceRow.Key(r.Invoice), r => r.Invoice);
        await ExcelService.ExportAdjustmentsAsync(path, changed.Select(r => (r.Invoice, loaded[PortalInvoiceRow.Key(r.Invoice.Original!)].FirstOrDefault())).ToList(), DateTime.Now, ct);
        Message = $"Đã xuất so sánh {changed.Count} hóa đơn thay thế/điều chỉnh với HĐ gốc ra {path}";
        OfferOpenFolder(Path.GetDirectoryName(path)!, path);
    });
    private async Task<PortalCompanyProfile> LookupCompanyAsync(string taxCode, CancellationToken ct)
    {
        using var lookup = new GdtCompanyLoginPortal(portalRuntime);
        return await lookup.LookupCompanyAsync(taxCode, ct);
    }
    [RelayCommand] private Task EditCompanyAsync() => SelectedCompany == null ? Task.CompletedTask : EditCompany(SelectedCompany);
    private Task EditCompany(AccountProfile? original) => Run(async ct =>
    {
        var editor = new AccountEditorViewModel(original, LookupCompanyAsync);
        var dialog = new AccountDialog { DataContext = editor, Owner = System.Windows.Application.Current.MainWindow };
        if (dialog.ShowDialog() != true) return;
        await db.SaveAccountsAsync([editor.Account], ct); await ReloadAccounts(ct); await LoadAccount(ct); Message = "Đã lưu doanh nghiệp.";
    });
    [RelayCommand] private Task DeleteCompanyAsync() => Run(async ct =>
    {
        var a = SelectedCompany ?? throw new InvalidDataException("Chọn doanh nghiệp trong danh sách.");
        if (!Confirm($"Xóa {a.BusinessName} ({a.TaxCode})?\nHóa đơn, thông tin đăng nhập, tờ khai và công việc liên quan trong database sẽ bị xóa. File gốc trên đĩa vẫn được giữ. Nên sao lưu trước.")) return;
        await db.DeleteAccountAsync(a.Id, ct); portalRuntime.Sessions.Logout(new SessionKey(a.Id, TaxPortalKind.EInvoice)); await ReloadAccounts(ct); await LoadAccount(ct); Message = "Đã xóa doanh nghiệp; các file gốc được giữ nguyên.";
    });
    [RelayCommand] private Task ImportCompaniesAsync() => Run(async ct =>
    {
        var path = OpenFile("Excel (*.xlsx)|*.xlsx"); if (path == null) return;
        var rows = await excel.PreviewAccountsAsync(path, ct);
        var preview = new ImportPreviewDialog(rows) { Owner = System.Windows.Application.Current.MainWindow };
        if (preview.ShowDialog() != true) return;
        var count = await excel.ImportAccountsAsync(rows, preview.UpdateDuplicates, ct);
        await ReloadAccounts(ct); await LoadAccount(ct); Message = $"Đã nhập {count} doanh nghiệp; bỏ qua {rows.Count(r => r.Error.Length > 0)} dòng lỗi.";
    });
    [RelayCommand] private Task ExportCompaniesAsync() => Run(async ct => { var path = SaveFile("DoanhNghiep.xlsx", "Excel (*.xlsx)|*.xlsx"); if (path != null) { await ExcelService.ExportAccountsAsync(path, AccountResults, ct); Message = "Đã xuất danh sách, không có mật khẩu."; } });
    [RelayCommand] private Task AccountTemplateAsync() => Run(async ct => { var path = SaveFile("MauDoanhNghiep.xlsx", "Excel (*.xlsx)|*.xlsx"); if (path != null) { await ExcelService.TemplateAsync(path, ct); Message = "Đã tạo mẫu. Định dạng cột MST là Text trước khi nhập."; } });
    [RelayCommand] private Task ImportXmlFilesAsync() => Run(async ct =>
    {
        var account = RequireAccount(); var dialog = new OpenFileDialog { Filter = "XML (*.xml)|*.xml", Multiselect = true };
        if (dialog.ShowDialog() == true) await ImportXml(account, dialog.FileNames, ct);
    });
    [RelayCommand] private Task ImportXmlFolderAsync() => Run(async ct =>
    {
        var account = RequireAccount(); var dialog = new OpenFolderDialog { Title = "Chọn thư mục chứa XML hóa đơn" };
        if (dialog.ShowDialog() != true) return;
        var paths = await Task.Run(() => Directory.EnumerateFiles(dialog.FolderName, "*.xml", new EnumerationOptions { RecurseSubdirectories = RecursiveImport, AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = false }).ToArray(), ct);
        await ImportXml(account, paths, ct);
    });
    private async Task ImportXml(AccountProfile account, string[] paths, CancellationToken ct)
    {
        if (paths.Length == 0) throw new InvalidDataException("Không có XML trong thư mục.");
        var job = new BatchJob { AccountId = account.Id, Files = paths.Select(p => new JobFile { Path = p }).ToList() }; var progress = Progress();
        await Task.Run(() => jobs.RunImportAsync(job, account, progress, ct), CancellationToken.None);
        await LoadAccount(CancellationToken.None); Message = job.Summary + ". Xem Công việc đang chạy để xem lỗi/thử lại.";
    }
    [RelayCommand] private Task RetryJobAsync() => Run(async ct =>
    {
        var job = SelectedJob ?? throw new InvalidDataException("Chọn công việc để thử lại.");
        if (job.Kind != "ImportXml") throw new InvalidDataException("Để thử lại xuất báo cáo, mở Báo cáo Excel và chọn file đích mới.");
        var account = Accounts.Single(a => a.Id == job.AccountId); var progress = Progress();
        await Task.Run(() => jobs.RunImportAsync(job, account, progress, ct), CancellationToken.None);
        await LoadAccount(CancellationToken.None); Message = job.Summary;
    });
    [RelayCommand] private Task ExportReportAsync() => Run(async ct =>
    {
        if (FromDate.Date > ToDate.Date) throw new InvalidDataException("Ngày bắt đầu phải trước ngày kết thúc.");
        var a = RequireAccount(); Filter();
        var invoices = filteredInvoices.Where(r => !ExportSelectedOnly || r.IsSelected).Select(r => r.Invoice).ToList();
        if (invoices.Count == 0) throw new InvalidDataException("Không có hóa đơn phù hợp hoặc chưa tích chọn hóa đơn.");
        var path = SaveFile($"BaoCao_{a.TaxCode}_{DateTime.Now:yyyyMMdd_HHmmss}.xlsx", "Excel (*.xlsx)|*.xlsx"); if (path == null) return;
        var job = new BatchJob { AccountId = a.Id, Kind = "ExportExcel", Status = SyncJobStatus.Running, Files = [new() { Path = path }] };
        await db.SaveJobAsync(job, ct);
        var progress = Progress();
        try { await Task.Run(() => ExcelService.ExportInvoicesAsync(path, invoices, progress, ct), ct); job.Files[0].Done = true; job.Status = SyncJobStatus.Completed; Message = $"Đã ghi và kiểm tra file Excel: {path}"; }
        catch (OperationCanceledException) { job.Status = SyncJobStatus.Cancelled; throw; }
        catch { job.Status = SyncJobStatus.Failed; job.Files[0].Error = "Xuất thất bại; chạy lại từ trang Báo cáo Excel."; throw; }
        finally { await db.SaveJobAsync(job); await LoadJobs(CancellationToken.None); }
    });
    [RelayCommand] private void ViewInvoice()
    {
        if (SelectedInvoice == null) return;
        new InvoiceDialog { DataContext = SelectedInvoice, Owner = System.Windows.Application.Current.MainWindow }.ShowDialog();
    }
    [RelayCommand] private Task ViewHtmlAsync() => Run(async ct => { if (SelectedInvoice != null) OpenTrusted(await DocumentService.SaveHtmlAsync(SelectedInvoice.Invoice, ct)); });
    [RelayCommand] private Task ExportXmlAsync(string scope) => Run(async ct =>
    {
        RequireAccount();
        var rows = filteredInvoices.Where(r => scope == "all" || r.IsSelected).ToList();
        if (rows.Count == 0) throw new InvalidDataException("Chưa có hóa đơn phù hợp/được tích chọn.");
        var dialog = new OpenFolderDialog { Title = "Thư mục nhận bản sao XML đã lưu" }; if (dialog.ShowDialog() != true) return;
        var progress = Progress();
        await Task.Run(async () =>
        {
            for (var i = 0; i < rows.Count; i++)
            {
                ct.ThrowIfCancellationRequested(); var invoice = rows[i].Invoice;
                var bytes = await File.ReadAllBytesAsync(invoice.Detail.SourceXmlPath!, ct);
                if (!Convert.ToHexString(SHA256.HashData(bytes)).Equals(invoice.Hash, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("XML lưu trữ đã bị thay đổi; dừng xuất để kiểm tra.");
                await FileStorage.StoreImmutableAsync(bytes, dialog.FolderName, invoice.Hash + ".xml", ct);
                progress.Report(new("Đang sao chép XML", i + 1, rows.Count));
            }
        }, ct);
        Message = $"Đã sao chép và kiểm tra SHA-256 của {rows.Count} XML.";
    });
    [RelayCommand] private Task OpenXmlAsync() => Run(ct => { if (SelectedInvoice?.Detail.SourceXmlPath is string path) { if (!File.Exists(path)) throw new InvalidDataException("Không tìm thấy XML gốc."); Process.Start(new ProcessStartInfo("notepad.exe") { ArgumentList = { path }, UseShellExecute = false }); } return Task.CompletedTask; });
    [RelayCommand] private Task OpenStorageAsync() => Run(ct => { Directory.CreateDirectory(settings.InvoiceRoot); OpenTrusted(settings.InvoiceRoot); return Task.CompletedTask; });
    [RelayCommand] private void OpenPortal() => OpenTrusted("https://hoadondientu.gdt.gov.vn/");
    [RelayCommand] private void OpenEtax() => OpenTrusted("https://thuedientu.gdt.gov.vn/");
    [RelayCommand] private Task ImportFilingAsync() => Run(async ct =>
    {
        var a = RequireAccount(); var path = OpenFile("Tờ khai XML/PDF|*.xml;*.pdf"); if (path == null) return;
        var stored = await Task.Run(() => DocumentService.ImportFilingAsync(path, settings.InvoiceRoot, a.Id, ct), ct);
        var record = new FilingRecord { AccountId = a.Id, Path = stored, Hash = Path.GetFileNameWithoutExtension(stored), Code = FilingCode, Period = FilingPeriod, Status = FilingStatus };
        await db.SaveFilingAsync(record, ct); await LoadAccount(ct); Message = "Đã lưu tờ khai offline. Trạng thái do người dùng nhập.";
    });
    [RelayCommand] private Task SaveFilingAsync() => Run(async ct =>
    {
        var f = SelectedFiling ?? throw new InvalidDataException("Chọn tờ khai cần sửa."); f.Code = FilingCode; f.Period = FilingPeriod; f.Status = FilingStatus; await db.SaveFilingAsync(f, ct); await LoadAccount(ct); Message = "Đã lưu thông tin tờ khai.";
    });
    [RelayCommand] private Task OpenFilingAsync() => Run(ct =>
    {
        if (SelectedFiling is not { } f || !File.Exists(f.Path)) throw new InvalidDataException("Chọn tờ khai có file còn tồn tại.");
        var extension = Path.GetExtension(f.Path).ToLowerInvariant();
        if (extension == ".xml") Process.Start(new ProcessStartInfo("notepad.exe") { ArgumentList = { Path.GetFullPath(f.Path) }, UseShellExecute = false });
        else if (extension == ".pdf") OpenTrusted(Path.GetFullPath(f.Path));
        else throw new InvalidDataException("Chỉ mở tờ khai XML hoặc PDF.");
        return Task.CompletedTask;
    });
    [RelayCommand] private void AddMapping() => Mappings.Add(new());
    [RelayCommand] private Task SaveMappingsAsync() => Run(async ct => { await db.SaveMappingsAsync(RequireAccount().Id, Mappings); Message = "Đã lưu mapping của doanh nghiệp."; });
    [RelayCommand] private Task ExportMappingsAsync() => Run(async ct => { RequireAccount(); var path = SaveFile("MappingThamKhao.xlsx", "Excel (*.xlsx)|*.xlsx"); if (path != null) { await ExcelService.WriteAsync(path, Mappings.ToArray(), ct); Message = "Đã xuất mapping tham khảo; chưa xác minh tương thích MISA."; } });
    [RelayCommand] private void AddPdf()
    {
        var d = new OpenFileDialog { Filter = "PDF (*.pdf)|*.pdf", Multiselect = true }; if (d.ShowDialog() == true) foreach (var p in d.FileNames) PdfFiles.Add(p);
    }
    [RelayCommand] private void RemovePdf() { if (SelectedPdf != null) PdfFiles.Remove(SelectedPdf); }
    [RelayCommand] private void MovePdfUp() { var i = SelectedPdf == null ? -1 : PdfFiles.IndexOf(SelectedPdf); if (i > 0) PdfFiles.Move(i, i - 1); }
    [RelayCommand] private void MovePdfDown() { var i = SelectedPdf == null ? -1 : PdfFiles.IndexOf(SelectedPdf); if (i >= 0 && i < PdfFiles.Count - 1) PdfFiles.Move(i, i + 1); }
    [RelayCommand] private Task MergePdfAsync() => Run(async ct => { if (PdfFiles.Count == 0) throw new InvalidDataException("Thêm PDF cần ghép và sắp xếp thứ tự trước."); var path = SaveFile("PDFDaGhep.pdf", "PDF (*.pdf)|*.pdf"); if (path != null) { await DocumentService.MergePdfAsync(PdfFiles.ToList(), path, ct); Message = "Đã ghép PDF theo thứ tự hiển thị."; } });
    [RelayCommand] private void ChooseStorage() { var d = new OpenFolderDialog(); if (d.ShowDialog() == true) StorageRoot = d.FolderName; }
    [RelayCommand] private Task SaveSettingsAsync() => Run(ct => { settings.InvoiceRoot = StorageRoot; settings.Save(); Message = "Đã lưu thư mục cho tài liệu nhập mới. File cũ giữ nguyên vị trí."; return Task.CompletedTask; });
    [RelayCommand] private Task BackupAsync() => Run(async ct => { var path = SaveFile($"Backup_{DateTime.Now:yyyyMMdd_HHmmss}.db", "SQLite (*.db)|*.db"); if (path != null) { await Task.Run(() => db.Backup(path), ct); Message = "Đã sao lưu database. Cần sao chép cả thư mục tài liệu để có bản sao lưu đầy đủ."; } });
    [RelayCommand] private Task RestoreAsync() => Run(async ct =>
    {
        var path = OpenFile("SQLite (*.db)|*.db"); if (path == null || !Confirm("Khôi phục sẽ thay thế dữ liệu database hiện tại. Phần mềm tự giữ bản sao trước khi khôi phục. File XML/PDF cần có ở đường dẫn gốc. Tiếp tục?")) return;
        // Bản sao lưu phiên bản cũ được nâng lên schema hiện tại ngay, không đợi lần mở app sau.
        await Task.Run(() => db.Restore(path), ct); await db.InitializeAsync(ct); await jobs.RecoverAsync(ct); await ReloadAccounts(ct); await LoadAccount(ct); Message = "Đã khôi phục database.";
    });
    /// <summary>Sau khi xuất: hỏi có mở thư mục không; có file thì Explorer chọn sẵn file đó.</summary>
    private void OfferOpenFolder(string folder, string? file = null)
    {
        if (System.Windows.MessageBox.Show(Message + "\n\nMở thư mục vừa xuất?", "VN E-Invoice", System.Windows.MessageBoxButton.YesNo, System.Windows.MessageBoxImage.Question) != System.Windows.MessageBoxResult.Yes) return;
        if (file != null) Process.Start("explorer.exe", $"/select,\"{file}\""); else OpenTrusted(folder);
    }
    private static bool Confirm(string text) => System.Windows.MessageBox.Show(text, "Xác nhận", System.Windows.MessageBoxButton.YesNo, System.Windows.MessageBoxImage.Warning) == System.Windows.MessageBoxResult.Yes;
    private static string? OpenFile(string filter) { var d = new OpenFileDialog { Filter = filter }; return d.ShowDialog() == true ? d.FileName : null; }
    private static string? SaveFile(string name, string filter) { var d = new SaveFileDialog { FileName = name, Filter = filter, AddExtension = true }; return d.ShowDialog() == true ? d.FileName : null; }
    private static void OpenTrusted(string path) => Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
}
