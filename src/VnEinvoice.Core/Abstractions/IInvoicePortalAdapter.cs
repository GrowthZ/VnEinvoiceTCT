using VnEinvoice.Core.Models;

namespace VnEinvoice.Core.Abstractions;

/// <summary>
/// Hợp đồng adapter; CHƯA có implementation kết nối live.
/// Endpoint & JSON schema trong prompt gốc chưa được xác thực.
/// Không tự động vượt CAPTCHA hoặc vượt cơ chế kiểm soát truy cập.
/// </summary>
public interface IInvoicePortalAdapter
{
    Task<CaptchaChallenge> GetCaptchaAsync(Guid accountId, CancellationToken ct);
    Task<LoginResult> LoginAsync(Guid accountId, string taxCode, string password,
        string captchaAnswer, string challengeKey, CancellationToken ct);
    /// <param name="progress">Báo hóa đơn mới ngay từng trang, và mỗi phần (tháng × nguồn) một lần PartLoaded khi tải xong lượt đầu, kể cả phần rỗng hoặc bị bỏ qua.</param>
    /// <param name="origins">Nguồn của cổng cần tra; null = tất cả.</param>
    /// <param name="captcha">Hỏi người dùng mã CAPTCHA mà cổng bắt nhập cho từng request tra cứu HĐ máy tính tiền; null = không tra được nguồn đó (báo thiếu).</param>
    Task<InvoiceSearchResult> SearchAsync(Guid accountId,
        DateOnly fromDate, DateOnly toDate, InvoiceDirection direction, CancellationToken ct, IProgress<InvoiceSearchProgress>? progress = null, IReadOnlyCollection<string>? origins = null,
        SearchCaptchaSolver? captcha = null);
    Task<Stream> DownloadXmlAsync(Guid accountId, string invoiceId, CancellationToken ct);
}

/// <summary>Skipped: tháng + nguồn chưa tải được vì cổng không phản hồi, vd "10/2026 (HĐ điện tử)"; khác rỗng nghĩa là danh sách CHƯA đủ.</summary>
public sealed record InvoiceSearchResult(IReadOnlyList<InvoiceMetadata> Invoices, IReadOnlyList<string> Skipped);
/// <summary>
/// Found: hóa đơn chưa báo trước đó. PartLoaded: một phần (tháng HĐ điện tử hoặc kỳ HĐ máy tính tiền) đã xong, kể cả rỗng hoặc bị bỏ qua.
/// Đầu mỗi lượt báo một lần PlannedParts (số phần sẽ báo PartLoaded) và CaptchaParts (số kỳ HĐ máy tính tiền phải nhập CAPTCHA, không tính kỳ dùng lại).
/// </summary>
public sealed record InvoiceSearchProgress(IReadOnlyList<InvoiceMetadata> Found, bool PartLoaded, int PlannedParts = 0, int CaptchaParts = 0);

/// <summary>Ảnh CAPTCHA (SVG) của /api/captcha; Key gửi lại cùng mã người dùng nhập.</summary>
public sealed record SearchCaptcha(string Key, string Svg);
/// <param name="Purpose">Request đang cần mã, vd "HĐ máy tính tiền bán ra • 01/10–10/10/2026 • trang 2".</param>
/// <param name="Remaining">Số kỳ HĐ máy tính tiền của chiều này chưa xong, kể cả kỳ đang hỏi (mỗi kỳ cần ít nhất một mã).</param>
/// <param name="Error">Vì sao phải nhập lại, vd cổng báo mã sai; null = lần đầu.</param>
/// <param name="NewCaptchaAsync">Lấy ảnh CAPTCHA mới (mỗi lần gọi là một mã mới).</param>
public sealed record SearchCaptchaRequest(InvoiceDirection Direction, string Purpose, int Remaining, string? Error, Func<CancellationToken, Task<SearchCaptcha>> NewCaptchaAsync);
public sealed record SearchCaptchaAnswer(string Key, string Value);
/// <summary>Người dùng tự nhập mã. Trả null = bỏ qua HĐ máy tính tiền còn lại của lượt tìm; các kỳ đó được báo thiếu, không bỏ im lặng.</summary>
public delegate Task<SearchCaptchaAnswer?> SearchCaptchaSolver(SearchCaptchaRequest request, CancellationToken ct);

public sealed record CaptchaChallenge(byte[] ImageBytes, string ChallengeKey);
public sealed record LoginResult(bool Succeeded, string? ErrorCode);
