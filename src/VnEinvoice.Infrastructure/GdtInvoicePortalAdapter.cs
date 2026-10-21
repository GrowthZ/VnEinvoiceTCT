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
    /// Mỗi (tháng × nguồn) là một phần độc lập: cổng giới hạn 1 tháng/lần và 50 dòng/trang nên đây là số request tối thiểu.
    /// Mọi phần được khởi chạy cùng lúc, tháng mới nhất trước; số request thực sự song song do Limiter của runtime giới hạn
    /// (PortalConcurrency mỗi MST). Một request chậm không còn chặn cả hàng, và progress báo từng trang ngay khi về để giao diện hiện dần như trang web.
    /// </summary>
    public async Task<InvoiceSearchResult> SearchAsync(Guid accountId, DateOnly fromDate, DateOnly toDate, InvoiceDirection direction, CancellationToken ct, IProgress<InvoiceSearchProgress>? progress = null, IReadOnlyCollection<string>? origins = null)
    {
        if (fromDate > toDate) throw new InvalidDataException("Khoảng ngày tra cứu không hợp lệ.");
        var parts = new List<(DateOnly Start, DateOnly End, string Origin)>();
        // Cổng trả 400 "Khoảng thời gian tìm kiếm không được lớn hơn 1 tháng" nên chia theo tháng dương lịch.
        for (var start = fromDate; start <= toDate; start = new DateOnly(start.Year, start.Month, 1).AddMonths(1))
        {
            var end = new DateOnly(start.Year, start.Month, 1).AddMonths(1).AddDays(-1);
            if (end > toDate) end = toDate;
            parts.AddRange(new[] { Electronic, CashRegister }.Where(o => origins == null || origins.Contains(o)).Select(origin => (start, end, origin)));
        }
        // Mọi phần tải xong lượt đầu rồi mới lấy mẫu kiểm tra HĐ máy tính tiền: danh sách hiện nhanh như trước, việc kiểm tra chạy sau.
        var pending = parts.Count; var loaded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        // Tháng mới nhất trước, HĐ điện tử trước máy tính tiền: phần hay dùng nhất hiện sớm nhất.
        var results = await Task.WhenAll(parts.OrderByDescending(p => p.Start).ThenBy(p => p.Origin == CashRegister).Select(async part =>
        {
            var reported = new HashSet<string>(); var isLoaded = 0;
            void Loaded()
            {
                if (Interlocked.Exchange(ref isLoaded, 1) != 0) return;
                progress?.Report(new([], true));
                if (Interlocked.Decrement(ref pending) == 0) loaded.TrySetResult();
            }
            try
            {
                return await SearchMonthAsync(accountId, part.Start, part.End, part.Origin, direction, ct,
                    page => { var fresh = page.Where(i => reported.Add(i.Id)).ToList(); if (fresh.Count > 0) progress?.Report(new(fresh, false)); },
                    () => { Loaded(); return loaded.Task.WaitAsync(ct); });
            }
            finally { Loaded(); }
        }));
        Array.Reverse(results); // về thứ tự thời gian
        return new(results.SelectMany(r => r.Invoices).ToList(), results.Where(r => r.Skipped != null).Select(r => r.Skipped!).ToList());
    }
    /// <param name="found">Hóa đơn của từng phản hồi, kể cả phản hồi từ nguồn thiếu (đều là hóa đơn thật, tập con của nguồn đủ).</param>
    private async Task<(IReadOnlyList<InvoiceMetadata> Invoices, string? Skipped)> SearchMonthAsync(Guid accountId, DateOnly start, DateOnly end, string origin, InvoiceDirection direction, CancellationToken ct,
        Action<IReadOnlyList<InvoiceMetadata>> found, Func<Task> beforeSampling)
    {
        var kind = direction == InvoiceDirection.Incoming ? "purchase" : "sold";
        // Form mua vào bắt chọn "Kết quả kiểm tra" (ttxly 5/6/8), nhưng API chấp nhận bỏ lọc và trả đủ cả ba
        // (đo 13/10/2026: 120 = 92 + 28 + 0) nên một request thay cho ba.
        var search = string.Create(CultureInfo.InvariantCulture, $"tdlap=ge={start:dd/MM/yyyy}T00:00:00;tdlap=le={end:dd/MM/yyyy}T23:59:59");
        try
        {
            return (await InvoicePagination.CollectAsync(async (cursor, cancellation) =>
            {
                // Cổng giới hạn size ≤ 50 (size lớn hơn trả 500 "phải nhỏ hơn hoặc bằng 50").
                var path = $"/api/{origin}/invoices/{kind}?sort=tdlap:desc&size=50&search={search}";
                if (cursor != null) path += "&state=" + Uri.EscapeDataString(cursor);
                // Frontend chỉ gắn Action "Tìm kiếm" cho trang đầu; bấm trang sau thì Action rỗng.
                var action = cursor == null ? $"Tìm kiếm ({Tab(origin, direction)})" : "";
                using var response = await ClientFor(origin).SendAsync(new(accountId, TaxPortalKind.EInvoice), () => PortalGet(path, action), cancellation);
                await EnsureSuccessAsync(response, cancellation);
                using var document = await GdtCompanyLoginPortal.ReadJson(response, cancellation); var root = document.RootElement;
                if (!root.TryGetProperty("datas", out var data) || data.ValueKind != JsonValueKind.Array) throw new InvalidDataException("Phản hồi tra cứu thiếu danh sách hóa đơn.");
                var next = !root.TryGetProperty("state", out var state) || state.ValueKind == JsonValueKind.Null ? null : state.ValueKind == JsonValueKind.String ? state.GetString() : throw new InvalidDataException("Cursor tra cứu không hợp lệ.");
                int? total = root.TryGetProperty("total", out var count) && count.ValueKind == JsonValueKind.Number && count.TryGetInt32(out var number) ? number : null;
                var items = data.EnumerateArray().Select(row => Parse(row, origin, accountId, direction)).ToList();
                found(items);
                return new InvoicePage(items, next, total, string.IsNullOrEmpty(next));
            }, ct, origin == CashRegister ? CashRegisterSamples : 1, beforeSampling), null);
        }
        // Cổng quá tải/treo (xem GdtPortalRuntime) hoặc vẫn 429 sau khi đã retry: bỏ cả tháng của nguồn đó và báo thiếu,
        // giữ các tháng đã tải thay vì hủy toàn bộ lượt tra cứu.
        catch (Exception ex) when (!ct.IsCancellationRequested
            && ex is OperationCanceledException or HttpRequestException or CircuitOpenException or DownloadException { Code: DownloadErrorCode.ServerUnavailable or DownloadErrorCode.RateLimited })
        {
            return ([], start.ToString("MM/yyyy", CultureInfo.InvariantCulture) + (origin == CashRegister ? " (HĐ máy tính tiền)" : " (HĐ điện tử)"));
        }
    }
    /// <summary>
    /// Đo 17/10/2026: sco-query trả ngẫu nhiên từ nguồn đủ hoặc nguồn thiếu (~57% request rơi vào nguồn thiếu), không header/trường nào phân biệt.
    /// Phần nhỏ (1 trang) chỉ biết có nguồn đủ khi một phản hồi trả total cao hơn, nên lấy tới 10 mẫu: sót còn ~0,57^10 ≈ 0,4% mỗi phần bị lệch.
    /// Thấy hai total khác nhau là dừng sớm (thường 2–3 mẫu); mẫu được lấy sau khi mọi phần tải xong lượt đầu. HĐ điện tử (query) không lệch nên 1 mẫu.
    /// </summary>
    // ponytail: lấy mẫu theo xác suất, phần không lệch (kể cả rỗng) tốn 9 request thêm; khi cổng hết lệch (total sco-query giống nhau giữa các lần gọi) thì đặt về 1.
    private const int CashRegisterSamples = 10;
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
            OriginalNote = Get("gchdgoc", false)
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
