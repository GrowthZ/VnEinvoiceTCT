using System.Collections.Concurrent;
using System.Globalization;
using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.Json;
using VnEinvoice.Application;
using VnEinvoice.Core.Abstractions;
using VnEinvoice.Core.Models;
using VnEinvoice.Core.Networking;

namespace VnEinvoice.Infrastructure;

/// <summary>Kind = lhdon; API xem chi tiết của frontend gửi kèm khi có. Direction chỉ để gắn header Action như trang tra cứu.</summary>
public sealed record GdtInvoiceIdentity(string Origin, string ProviderId, string SellerTaxCode, string Template, string Symbol, string Number, string Kind = "", InvoiceDirection Direction = InvoiceDirection.Outgoing);
public sealed class GdtInvoicePortalAdapter(GdtPortalRuntime runtime) : IInvoicePortalAdapter
{
    private readonly ConcurrentDictionary<Guid, GdtCompanyLoginPortal> loginPortals = new();
    public async Task<VnEinvoice.Core.Abstractions.CaptchaChallenge> GetCaptchaAsync(Guid accountId, CancellationToken ct)
    {
        var challenge = await loginPortals.GetOrAdd(accountId, id => new(runtime, id)).GetCaptchaAsync(ct);
        return new(Encoding.UTF8.GetBytes(challenge.Svg), challenge.Key);
    }
    public async Task<LoginResult> LoginAsync(Guid accountId, string taxCode, string password, string captchaAnswer, string challengeKey, CancellationToken ct)
    {
        if (!loginPortals.TryRemove(accountId, out var portal)) return new(false, "CaptchaRequired");
        using (portal)
        {
            try { var profile = await portal.LoginAsync(taxCode, password, challengeKey, captchaAnswer, ct); if (profile.TaxCode != taxCode) return new(false, "AccountMismatch"); portal.PreserveSession(accountId); return new(true, null); }
            catch (InvalidDataException) { return new(false, "AuthenticationFailed"); }
        }
    }
    /// <summary>query = HĐ điện tử, sco-query = HĐ có mã khởi tạo từ máy tính tiền.</summary>
    public const string Electronic = "query", CashRegister = "sco-query";
    /// <summary>Ghi chú trong InvoiceSearchResult.Skipped cho kỳ HĐ máy tính tiền không tra vì người dùng bỏ qua CAPTCHA.</summary>
    public const string NoCaptchaNote = "chưa nhập CAPTCHA";
    /// <summary>
    /// Gửi như trang /tra-cuu/tra-cuu-hoa-don: axios interceptor của frontend gắn Action, End-Point; search không mã hóa URL.
    /// Đo 13/10/2026, cùng tháng, cùng size 50: kiểu cũ (search mã hóa, thiếu header) được cổng xử lý trung vị 20 giây, kiểu trình duyệt 2 giây.
    /// </summary>
    private static HttpRequestMessage PortalGet(string path, string action)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.TryAddWithoutValidation("Action", Uri.EscapeDataString(action).Replace("%28", "(").Replace("%29", ")")); // = encodeURIComponent
        request.Headers.TryAddWithoutValidation("End-Point", "/tra-cuu/tra-cuu-hoa-don");
        request.Headers.Referrer = new("https://hoadondientu.gdt.gov.vn/tra-cuu/tra-cuu-hoa-don");
        request.Headers.AcceptLanguage.ParseAdd("vi");
        return request;
    }
    /// <summary>Tên tab trong chuỗi Action của frontend, vd "hóa đơn máy tính tiền mua vào".</summary>
    private static string Tab(string origin, InvoiceDirection direction) => "hóa đơn " + (origin == CashRegister ? "máy tính tiền " : "") + (direction == InvoiceDirection.Incoming ? "mua vào" : "bán ra");
    /// <summary>Nhãn tthai đúng như cổng; dùng chung cho bộ lọc trạng thái trên giao diện.</summary>
    public static readonly IReadOnlyDictionary<int, string> StatusLabels = new Dictionary<int, string>() { [1] = "Hóa đơn mới", [2] = "Hóa đơn thay thế", [3] = "Hóa đơn điều chỉnh", [4] = "Hóa đơn đã bị thay thế", [5] = "Hóa đơn đã bị điều chỉnh", [6] = "Hóa đơn đã bị hủy" };
    private static readonly Dictionary<int, string> ProcessingLabels = new() { [0] = "Cục Thuế đã nhận", [1] = "Đang tiến hành kiểm tra điều kiện cấp mã", [2] = "CQT từ chối hóa đơn theo từng lần phát sinh", [3] = "Hóa đơn đủ điều kiện cấp mã", [4] = "Hóa đơn không đủ điều kiện cấp mã", [5] = "Đã cấp mã hóa đơn", [6] = "Cục Thuế đã nhận không mã", [7] = "Đã kiểm tra định kỳ HĐĐT không có mã", [8] = "Cục Thuế đã nhận hóa đơn có mã khởi tạo từ máy tính tiền" };
    /// <summary>
    /// HĐ điện tử: mỗi tháng dương lịch một phần (cổng trả 400 "Khoảng thời gian tìm kiếm không được lớn hơn 1 tháng").
    /// HĐ máy tính tiền: từ 11/2026 cổng chỉ cho tra tối đa 10 ngày/lần và mỗi request (kể cả từng trang) phải kèm CAPTCHA,
    /// nên chia thành các kỳ ≤ 10 ngày liền nhau (ít CAPTCHA nhất), kỳ đã tải đủ gần đây được dùng lại (xem CashRegisterCacheTtl).
    /// Mọi phần khởi chạy cùng lúc, mới nhất trước; số request song song do Limiter của runtime giới hạn (PortalConcurrency mỗi MST).
    /// HĐ điện tử không phải chờ CAPTCHA; progress báo từng trang ngay khi về để giao diện hiện dần như trang web.
    /// </summary>
    public async Task<InvoiceSearchResult> SearchAsync(Guid accountId, DateOnly fromDate, DateOnly toDate, InvoiceDirection direction, CancellationToken ct,
        IProgress<InvoiceSearchProgress>? progress = null, IReadOnlyCollection<string>? origins = null, SearchCaptchaSolver? captcha = null)
    {
        if (fromDate > toDate) throw new InvalidDataException("Khoảng ngày tra cứu không hợp lệ.");
        var parts = new List<(DateOnly Start, DateOnly End, string Origin, IReadOnlyList<InvoiceMetadata>? Reused)>();
        if (origins == null || origins.Contains(Electronic))
            for (var start = fromDate; start <= toDate; start = new DateOnly(start.Year, start.Month, 1).AddMonths(1))
            {
                var end = new DateOnly(start.Year, start.Month, 1).AddMonths(1).AddDays(-1);
                parts.Add((start, end > toDate ? toDate : end, Electronic, null));
            }
        if (origins == null || origins.Contains(CashRegister))
        {
            var cached = CachedWindows(accountId, direction);
            foreach (var window in SearchWindows.Plan(fromDate, toDate, cached.Keys, CashRegisterWindowDays))
                parts.Add((window.Start, window.End, CashRegister, window.Reused ? cached[(window.Start, window.End)] : null));
        }
        var remaining = parts.Count(p => p.Origin == CashRegister && p.Reused == null);
        progress?.Report(new([], false, parts.Count, remaining));
        var declined = 0;
        var session = new CashRegisterSearch(accountId, direction, captcha, () => Volatile.Read(ref remaining), () => Volatile.Write(ref declined, 1), () => Volatile.Read(ref declined) == 1);
        // Mới nhất trước, HĐ điện tử trước máy tính tiền: phần hay dùng nhất hiện sớm nhất.
        var results = await Task.WhenAll(parts.OrderByDescending(p => p.Start).ThenBy(p => p.Origin == CashRegister).Select(async part =>
        {
            var reported = new HashSet<string>();
            void Found(IReadOnlyList<InvoiceMetadata> page) { var fresh = page.Where(i => reported.Add(i.Id)).ToList(); if (fresh.Count > 0) progress?.Report(new(fresh, false)); }
            try
            {
                if (part.Reused is { } reused) { Found(reused); return (reused, null); }
                if (part.Origin == Electronic) return await SearchPartAsync(accountId, part.Start, part.End, part.Origin, direction, null, ct, Found);
                try
                {
                    var result = await SearchPartAsync(accountId, part.Start, part.End, part.Origin, direction, session, ct, Found);
                    if (result.Skipped == null) RememberWindow(accountId, direction, part.Start, part.End, result.Invoices);
                    return result;
                }
                finally { Interlocked.Decrement(ref remaining); }
            }
            finally { progress?.Report(new([], true)); }
        }));
        Array.Reverse(results); // về thứ tự thời gian
        return new(results.SelectMany(r => r.Invoices).ToList(), results.Where(r => r.Skipped != null).Select(r => r.Skipped!).ToList());
    }
    /// <summary>Ngữ cảnh CAPTCHA của một lượt tìm (một chiều): người dùng bỏ qua một lần thì các kỳ còn lại của lượt này cũng bỏ qua.</summary>
    private sealed record CashRegisterSearch(Guid AccountId, InvoiceDirection Direction, SearchCaptchaSolver? Solver, Func<int> Remaining, Action Decline, Func<bool> Declined);
    private sealed class CaptchaDeclinedException : Exception;
    private async Task<(IReadOnlyList<InvoiceMetadata> Invoices, string? Skipped)> SearchPartAsync(Guid accountId, DateOnly start, DateOnly end, string origin, InvoiceDirection direction,
        CashRegisterSearch? cashRegister, CancellationToken ct, Action<IReadOnlyList<InvoiceMetadata>> found)
    {
        var label = origin == CashRegister
            ? string.Create(CultureInfo.InvariantCulture, $"{start:dd/MM}–{end:dd/MM/yyyy} (HĐ máy tính tiền")
            : start.ToString("MM/yyyy", CultureInfo.InvariantCulture) + " (HĐ điện tử";
        if (cashRegister is { Solver: null } || cashRegister?.Declined() == true) return ([], label + ", " + NoCaptchaNote + ")");
        var kind = direction == InvoiceDirection.Incoming ? "purchase" : "sold";
        // Form mua vào bắt chọn "Kết quả kiểm tra" (ttxly 5/6/8), nhưng API chấp nhận bỏ lọc và trả đủ cả ba
        // (đo 13/10/2026: 120 = 92 + 28 + 0) nên một request thay cho ba.
        var search = string.Create(CultureInfo.InvariantCulture, $"tdlap=ge={start:dd/MM/yyyy}T00:00:00;tdlap=le={end:dd/MM/yyyy}T23:59:59");
        var page = 0;
        try
        {
            return (await InvoicePagination.CollectAsync(async (cursor, cancellation) =>
            {
                // Cổng giới hạn size ≤ 50 (size lớn hơn trả 500 "phải nhỏ hơn hoặc bằng 50"); HĐ máy tính tiền: mỗi trang một CAPTCHA nên luôn lấy tối đa.
                var path = $"/api/{origin}/invoices/{kind}?sort=tdlap:desc&size=50&search={search}";
                if (cursor != null) path += "&state=" + Uri.EscapeDataString(cursor);
                // Frontend chỉ gắn Action "Tìm kiếm" cho trang đầu; bấm trang sau thì Action rỗng.
                var action = cursor == null ? $"Tìm kiếm ({Tab(origin, direction)})" : "";
                page = cursor == null ? 1 : page + 1;
                using var response = cashRegister == null
                    ? await runtime.Client.SendAsync(new(accountId, TaxPortalKind.EInvoice), () => PortalGet(path, action), cancellation)
                    : await SendWithCaptchaAsync(cashRegister, path, action, $"{Tab(origin, direction)} • {label[..label.IndexOf(' ')]} • trang {page}", cancellation);
                await EnsureSuccessAsync(response, cancellation);
                using var document = await GdtCompanyLoginPortal.ReadJson(response, cancellation); var root = document.RootElement;
                if (!root.TryGetProperty("datas", out var data) || data.ValueKind != JsonValueKind.Array) throw new InvalidDataException("Phản hồi tra cứu thiếu danh sách hóa đơn.");
                var next = !root.TryGetProperty("state", out var state) || state.ValueKind == JsonValueKind.Null ? null : state.ValueKind == JsonValueKind.String ? state.GetString() : throw new InvalidDataException("Cursor tra cứu không hợp lệ.");
                int? total = root.TryGetProperty("total", out var count) && count.ValueKind == JsonValueKind.Number && count.TryGetInt32(out var number) ? number : null;
                var items = data.EnumerateArray().Select(row => Parse(row, origin, accountId, direction)).ToList();
                found(items);
                return new InvoicePage(items, next, total, string.IsNullOrEmpty(next));
            }, ct), null);
        }
        catch (CaptchaDeclinedException) { return ([], label + ", " + NoCaptchaNote + ")"); }
        // Cổng quá tải/treo (xem GdtPortalRuntime) hoặc vẫn 429 sau khi đã retry: bỏ phần đó và báo thiếu,
        // giữ các phần đã tải thay vì hủy toàn bộ lượt tra cứu.
        catch (Exception ex) when (!ct.IsCancellationRequested
            && ex is OperationCanceledException or HttpRequestException or CircuitOpenException or DownloadException { Code: DownloadErrorCode.ServerUnavailable or DownloadErrorCode.RateLimited })
        {
            return ([], label + ")");
        }
    }
    /// <summary>
    /// Như frontend (withCaptcha → lookupSearchPurchase/Sold, đọc JS 12/11/2026): lấy /api/captcha, người dùng nhập mã,
    /// ckey/cvalue gửi cả trên query string (axios params) lẫn header. Cổng báo sai mã thì hỏi mã mới cho đúng request đó.
    /// Giữ một chỗ trong CaptchaPipeline từ lúc hỏi tới khi có phản hồi: người dùng nhập mã kế tiếp trong lúc request trước đang chạy,
    /// nhưng không dồn quá PortalConcurrency mã đã nhập chờ gửi (mã để lâu có thể hết hạn).
    /// </summary>
    private async Task<HttpResponseMessage> SendWithCaptchaAsync(CashRegisterSearch search, string path, string action, string purpose, CancellationToken ct)
    {
        string? error = null;
        while (true)
        {
            var pipeline = captchaPipelines.GetOrAdd(search.AccountId, _ => new(runtime.Concurrency, runtime.Concurrency));
            await pipeline.WaitAsync(ct);
            try
            {
                if (search.Declined()) throw new CaptchaDeclinedException();
                var answer = await search.Solver!(new(search.Direction, purpose, search.Remaining(), error, token => GetSearchCaptchaAsync(search.AccountId, token)), ct);
                if (answer == null) { search.Decline(); throw new CaptchaDeclinedException(); }
                var url = $"{path}&ckey={Uri.EscapeDataString(answer.Key)}&cvalue={Uri.EscapeDataString(answer.Value.Trim())}";
                var response = await runtime.CashRegisterClient.SendAsync(new(search.AccountId, TaxPortalKind.EInvoice), () =>
                {
                    var request = PortalGet(url, action);
                    request.Headers.TryAddWithoutValidation("ckey", answer.Key);
                    request.Headers.TryAddWithoutValidation("cvalue", answer.Value.Trim());
                    return request;
                }, ct, notAuthFailure: IsCaptchaRejectionAsync);
                if (!await IsCaptchaRejectionAsync(response, ct)) return response;
                response.Dispose();
                error = "Cổng Thuế báo mã CAPTCHA chưa đúng hoặc đã hết hạn. Nhập mã trong ảnh mới.";
            }
            finally { pipeline.Release(); }
        }
    }
    private readonly ConcurrentDictionary<Guid, SemaphoreSlim> captchaPipelines = new();
    /// <summary>Lỗi 4xx mà message của cổng nói về CAPTCHA/mã xác thực (khác lỗi phiên đăng nhập).</summary>
    private static async Task<bool> IsCaptchaRejectionAsync(HttpResponseMessage response, CancellationToken ct)
    {
        if (response.IsSuccessStatusCode || (int)response.StatusCode is < 400 or >= 500 || response.StatusCode == HttpStatusCode.TooManyRequests) return false;
        // Đọc qua buffer (AuthenticatedHttpClient đã LoadIntoBuffer), không làm hỏng lần đọc sau ở EnsureSuccessAsync.
        if (response.Content.Headers.ContentLength > 64 * 1024) return false;
        try
        {
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            if (json.RootElement.ValueKind != JsonValueKind.Object) return false;
            var text = string.Join(" ", new[] { "message", "details" }.Select(f => json.RootElement.TryGetProperty(f, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : "")).ToLowerInvariant();
            return text.Contains("captcha") || text.Contains("mã xác thực") || text.Contains("mã kiểm tra") || text.Contains("mã bảo mật") || text.Contains("mã xác nhận");
        }
        catch (JsonException) { return false; }
    }
    /// <summary>Cùng /api/captcha với đăng nhập (frontend captchaGet, không gắn token), qua cookie của chính MST đó.</summary>
    private async Task<SearchCaptcha> GetSearchCaptchaAsync(Guid accountId, CancellationToken ct)
    {
        using var response = await runtime.Client.SendAsync(new(accountId, TaxPortalKind.EInvoice), () => PortalGet("/api/captcha", ""), ct, authenticated: false);
        await EnsureSuccessAsync(response, ct);
        using var json = await GdtCompanyLoginPortal.ReadJson(response, ct);
        string Field(string name) => json.RootElement.ValueKind == JsonValueKind.Object && json.RootElement.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";
        var (key, svg) = (Field("key"), Field("content"));
        if (key.Length == 0 || !svg.TrimStart().StartsWith("<svg", StringComparison.Ordinal) || svg.Length > 250_000)
            throw new InvalidDataException("Định dạng CAPTCHA của cổng Thuế đã thay đổi. Tra HĐ máy tính tiền trên trang HĐĐT.");
        return new(key, svg);
    }
    /// <summary>Đọc frontend 12/11/2026 kết hợp thông báo của cổng: tra HĐ máy tính tiền tối đa 10 ngày mỗi lần.</summary>
    public const int CashRegisterWindowDays = 10;
    /// <summary>
    /// Kỳ HĐ máy tính tiền đã tải đủ được giữ trong RAM để Tìm kiếm lại (đổi kỳ, đăng nhập lại giữa chừng, thử lại phần HĐ điện tử lỗi)
    /// không bắt nhập lại CAPTCHA. Chỉ giữ kỳ đã kết thúc trước hôm nay (giờ Việt Nam) vì kỳ đang diễn ra còn phát sinh hóa đơn;
    /// sau thời hạn này tải lại để nhận HĐ máy tính tiền gửi lên cổng muộn.
    /// </summary>
    private static readonly TimeSpan CashRegisterCacheTtl = TimeSpan.FromMinutes(60);
    private readonly ConcurrentDictionary<(Guid Account, InvoiceDirection Direction, DateOnly Start, DateOnly End), (DateTimeOffset At, IReadOnlyList<InvoiceMetadata> Invoices)> cashRegisterCache = new();
    private Dictionary<(DateOnly Start, DateOnly End), IReadOnlyList<InvoiceMetadata>> CachedWindows(Guid accountId, InvoiceDirection direction)
    {
        var fresh = DateTimeOffset.UtcNow - CashRegisterCacheTtl;
        foreach (var stale in cashRegisterCache.Where(e => e.Value.At < fresh).Select(e => e.Key).ToList()) cashRegisterCache.TryRemove(stale, out _);
        return cashRegisterCache.Where(e => e.Key.Account == accountId && e.Key.Direction == direction).ToDictionary(e => (e.Key.Start, e.Key.End), e => e.Value.Invoices);
    }
    private void RememberWindow(Guid accountId, InvoiceDirection direction, DateOnly start, DateOnly end, IReadOnlyList<InvoiceMetadata> invoices)
    {
        if (end < DateOnly.FromDateTime(DateTime.UtcNow.AddHours(7))) cashRegisterCache[(accountId, direction, start, end)] = (DateTimeOffset.UtcNow, invoices);
    }
    private AuthenticatedHttpClient ClientFor(string origin) => origin == CashRegister ? runtime.CashRegisterClient : runtime.Client;
    private static InvoiceMetadata Parse(JsonElement row, string origin, Guid account, InvoiceDirection direction)
    {
        string Get(string name, bool required = true)
        {
            var value = row.TryGetProperty(name, out var property) && property.ValueKind is JsonValueKind.Number or JsonValueKind.String ? property.ToString().Trim() : "";
            return !required || value.Length > 0 ? value : throw new InvalidDataException("Dữ liệu tra cứu thiếu " + name + "; không bỏ qua hóa đơn này.");
        }
        decimal Amount(string name) => row.TryGetProperty(name, out var property) && property.ValueKind == JsonValueKind.Number ? property.GetDecimal() : 0;
        var key = new GdtInvoiceIdentity(origin, Get("id"), Get("nbmst"), Get("khmshdon"), Get("khhdon"), Get("shdon"), Get("lhdon", false), direction);
        // tdlap là thời điểm UTC (vd 2026-06-30T17:00:00Z = 01/07 giờ Việt Nam); ngày hóa đơn tính theo UTC+7 như trình duyệt.
        DateTime? Day(string name) => DateTimeOffset.TryParse(Get(name, false), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var value) ? value.ToOffset(TimeSpan.FromHours(7)).Date : null;
        var issued = Day("tdlap") ?? throw new InvalidDataException("Ngày hóa đơn từ portal không hợp lệ.");
        int? Code(string name) => row.TryGetProperty(name, out var property) && property.ValueKind == JsonValueKind.Number && property.TryGetInt32(out var value) ? value : null;
        var status = Code("tthai") ?? 0; var processing = Code("ttxly");
        string seller = Get("nbten", false), buyerTaxCode = Get("nmmst", false), buyer = Get("nmten", false) is { Length: > 0 } name ? name : Get("nmtnmua", false);
        return new()
        {
            Id = JsonSerializer.Serialize(key), AccountId = account, Direction = direction, Origin = origin, InvoiceNumber = key.Number, InvoiceSymbol = key.Symbol, InvoiceTemplate = key.Template,
            SellerTaxCode = key.SellerTaxCode, SellerName = seller, BuyerTaxCode = buyerTaxCode, BuyerName = buyer,
            IssueDate = issued, SubTotal = Amount("tgtcthue"), TradeDiscount = Amount("ttcktmai"), FeeAmount = Amount("tgtphi"), TaxAmount = Amount("tgtthue"), TotalAmount = Amount("tgtttbso"),
            Status = status == 6 ? InvoiceLifecycleStatus.Cancelled : InvoiceLifecycleStatus.Unknown, StatusText = StatusLabels.GetValueOrDefault(status, status == 0 ? "" : "Mã trạng thái " + status),
            ProcessingText = processing is int p ? ProcessingLabels.GetValueOrDefault(p, "Mã kết quả " + p) : "",
            // Frontend báo "Không tồn tại hồ sơ gốc" khi hsgoc rỗng; thiếu hẳn trường thì vẫn thử tải.
            HasXml = !row.TryGetProperty("hsgoc", out var original) || original.ValueKind is JsonValueKind.Number || original.ValueKind == JsonValueKind.String && original.GetString()!.Trim().Length > 0,
            // HĐ thay thế/điều chỉnh trỏ về HĐ gốc cùng người bán, cùng nguồn: đủ khóa để tải bản in HĐ gốc khi nó nằm ngoài kỳ đã tìm.
            // tchat 2 = thay thế (như bản in của cổng), còn lại là điều chỉnh. Ngày gốc thiếu thì để default (= chưa rõ).
            Original = Get("shdgoc", false) is not { Length: > 0 } originalNumber ? null : new()
            {
                Id = JsonSerializer.Serialize(new GdtInvoiceIdentity(origin, "", key.SellerTaxCode, Get("khmshdgoc", false), Get("khhdgoc", false), originalNumber, Get("lhdgoc", false), direction)),
                AccountId = account, Direction = direction, Origin = origin, InvoiceNumber = originalNumber, InvoiceSymbol = Get("khhdgoc", false), InvoiceTemplate = Get("khmshdgoc", false),
                SellerTaxCode = key.SellerTaxCode, SellerName = seller, BuyerTaxCode = buyerTaxCode, BuyerName = buyer, IssueDate = Day("tdlhdgoc") ?? default,
                StatusText = StatusLabels[(Code("tchat") ?? status) == 2 ? 4 : 5]
            },
            OriginalNote = Get("gchdgoc", false),
            ProviderTaxCode = Get("msttcgp", false)
        };
    }
    /// <summary>Dữ liệu chi tiết mà nút "In hóa đơn" của cổng dùng để dựng bản in (frontend: lookupGetInvoiceDetail/MTT).</summary>
    public async Task<JsonDocument> GetDetailAsync(Guid accountId, string invoiceId, CancellationToken ct)
    {
        var identity = Identity(invoiceId);
        var parameters = new Dictionary<string, string> { ["nbmst"] = identity.SellerTaxCode, ["lhdon"] = identity.Kind, ["khhdon"] = identity.Symbol, ["shdon"] = identity.Number, ["khmshdon"] = identity.Template };
        var query = string.Join("&", parameters.Where(p => p.Value.Length > 0).Select(p => p.Key + "=" + Uri.EscapeDataString(p.Value)));
        using var response = await ClientFor(identity.Origin).SendAsync(new(accountId, TaxPortalKind.EInvoice), () => PortalGet($"/api/{identity.Origin}/invoices/detail?{query}", $"In hóa đơn ({Tab(identity.Origin, identity.Direction)})"), ct);
        await EnsureSuccessAsync(response, ct);
        // Response đã được buffer (tối đa 32 MB) ở AuthenticatedHttpClient; hóa đơn nhiều dòng có thể vượt 1 MB của ReadJson.
        try { return JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(ct), new JsonDocumentOptions { MaxDepth = 64 }); }
        catch (JsonException) { throw new DownloadException(DownloadErrorCode.Unknown, "Dữ liệu chi tiết hóa đơn từ cổng không đúng định dạng."); }
    }
    /// <summary>Ảnh nền/ô chữ ký của mẫu in trên cổng (file tĩnh công khai).</summary>
    public async Task<byte[]> GetPrintAssetAsync(Guid accountId, string name, CancellationToken ct)
    {
        if (name is not ("viewinvoice-bg.jpg" or "sign-check.jpg")) throw new ArgumentException("Ảnh mẫu in không được hỗ trợ.", nameof(name));
        using var response = await runtime.Client.SendAsync(new(accountId, TaxPortalKind.EInvoice), () => new(HttpMethod.Get, "/static/images/" + name), ct, authenticated: false);
        await EnsureSuccessAsync(response, ct);
        return await response.Content.ReadAsByteArrayAsync(ct);
    }
    private static GdtInvoiceIdentity Identity(string invoiceId)
    {
        var identity = JsonSerializer.Deserialize<GdtInvoiceIdentity>(invoiceId) ?? throw new InvalidDataException("Định danh hóa đơn không hợp lệ.");
        return identity.Origin is Electronic or CashRegister ? identity : throw new InvalidDataException("Nguồn hóa đơn chưa được xác minh.");
    }
    public async Task<Stream> DownloadXmlAsync(Guid accountId, string invoiceId, CancellationToken ct)
    {
        var identity = Identity(invoiceId);
        var query = string.Join("&", new Dictionary<string, string> { ["nbmst"] = identity.SellerTaxCode, ["khmshdon"] = identity.Template, ["khhdon"] = identity.Symbol, ["shdon"] = identity.Number }.Select(p => p.Key + "=" + Uri.EscapeDataString(p.Value)));
        using var response = await ClientFor(identity.Origin).SendAsync(new(accountId, TaxPortalKind.EInvoice), () => PortalGet($"/api/{identity.Origin}/invoices/export-xml?{query}", $"Xuất xml ({Tab(identity.Origin, identity.Direction)})"), ct);
        await EnsureSuccessAsync(response, ct);
        if (response.Content.Headers.ContentType?.MediaType?.Contains("html", StringComparison.OrdinalIgnoreCase) == true) throw new DownloadException(DownloadErrorCode.InvalidXml, "Cổng Thuế trả trang HTML thay vì XML. Xác thực lại trước khi thử lại.");
        var bytes = await response.Content.ReadAsByteArrayAsync(ct);
        if (bytes is not [(byte)'P', (byte)'K', ..]) return new MemoryStream(bytes, false);
        // Frontend lưu phản hồi thành invoice.zip; XML hóa đơn nằm bên trong.
        using var zip = new ZipArchive(new MemoryStream(bytes, false), ZipArchiveMode.Read);
        var entry = zip.Entries.FirstOrDefault(e => e.Name.Equals("invoice.xml", StringComparison.OrdinalIgnoreCase)) ?? zip.Entries.FirstOrDefault(e => e.Name.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
            ?? throw new DownloadException(DownloadErrorCode.InvalidXml, "File tải từ cổng không chứa XML hóa đơn.");
        const int limit = 20 * 1024 * 1024; // khớp giới hạn XML khi nhập; chặn zip bomb
        await using var input = entry.Open(); var xml = new MemoryStream(); var buffer = new byte[81920]; int read;
        while ((read = await input.ReadAsync(buffer, ct)) > 0)
        {
            if (xml.Length + read > limit) throw new DownloadException(DownloadErrorCode.InvalidXml, "XML hóa đơn vượt giới hạn 20 MB.");
            xml.Write(buffer, 0, read);
        }
        xml.Position = 0; return xml;
    }
    private static async Task EnsureSuccessAsync(HttpResponseMessage response, CancellationToken ct)
    {
        if (response.IsSuccessStatusCode) return;
        var code = response.StatusCode switch { HttpStatusCode.NotFound => DownloadErrorCode.InvoiceNotFound, HttpStatusCode.Forbidden => DownloadErrorCode.PermissionDenied, HttpStatusCode.TooManyRequests => DownloadErrorCode.RateLimited, _ => DownloadErrorCode.ServerUnavailable };
        // Chỉ hiện trường message của cổng (lỗi nghiệp vụ, vd "Không tồn tại hồ sơ gốc"), không hiện payload thô.
        var detail = "";
        try { using var json = await GdtCompanyLoginPortal.ReadJson(response, ct); if (json.RootElement.ValueKind == JsonValueKind.Object && json.RootElement.TryGetProperty("message", out var m) && m.ValueKind == JsonValueKind.String) detail = m.GetString()!.Trim(); }
        catch (InvalidDataException) { }
        throw new DownloadException(code, $"Cổng Thuế trả HTTP {(int)response.StatusCode}. " + (detail.Length > 0 ? detail[..Math.Min(detail.Length, 200)] : "Kiểm tra quyền truy cập hoặc thử lại sau."));
    }
}
