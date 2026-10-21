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
    Task<InvoiceSearchResult> SearchAsync(Guid accountId,
        DateOnly fromDate, DateOnly toDate, InvoiceDirection direction, CancellationToken ct, IProgress<InvoiceSearchProgress>? progress = null, IReadOnlyCollection<string>? origins = null);
    Task<Stream> DownloadXmlAsync(Guid accountId, string invoiceId, CancellationToken ct);
}

/// <summary>Skipped: tháng + nguồn chưa tải được vì cổng không phản hồi, vd "10/2026 (HĐ điện tử)"; khác rỗng nghĩa là danh sách CHƯA đủ.</summary>
public sealed record InvoiceSearchResult(IReadOnlyList<InvoiceMetadata> Invoices, IReadOnlyList<string> Skipped);
/// <summary>Found: hóa đơn chưa báo trước đó. Sau khi mọi phần PartLoaded, HĐ máy tính tiền còn được kiểm tra lại và có thể báo thêm Found.</summary>
public sealed record InvoiceSearchProgress(IReadOnlyList<InvoiceMetadata> Found, bool PartLoaded);

public sealed record CaptchaChallenge(byte[] ImageBytes, string ChallengeKey);
public sealed record LoginResult(bool Succeeded, string? ErrorCode);
