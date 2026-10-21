using VnEinvoice.Core.Models;

namespace VnEinvoice.Application;

public sealed record InvoicePage(IReadOnlyList<InvoiceMetadata> Invoices, string? NextCursor, int? Total, bool EndVerified);
public static class InvoicePagination
{
    private const int MaxLowRetries = 20;
    /// <summary>
    /// Cổng có thể trả từ nhiều nguồn lệch nhau: đo 17/10/2026 ở sco-query, mỗi request rơi ngẫu nhiên vào nguồn đủ hoặc nguồn thiếu
    /// (thiếu ~25% số dòng, luôn là tập con), total theo nguồn đã trả. Nên chỉ nhận trang có total = cao nhất đã thấy:
    /// trang total thấp hơn thì gọi lại đúng cursor đó; thấy total cao hơn thì đi lại từ đầu (các trang trước có thể từ nguồn thiếu).
    /// minSamples: số phản hồi tối thiểu trước khi tin total cao nhất, vì phần nhỏ có thể toàn trang rơi vào nguồn thiếu.
    /// Đã thấy hai total khác nhau tức đã gặp cả hai nguồn (đo chỉ có hai), không cần lấy thêm mẫu.
    /// beforeSampling: chờ trước khi lấy thêm mẫu, để việc kiểm tra không chen trước các phần chưa tải xong.
    /// </summary>
    public static async Task<IReadOnlyList<InvoiceMetadata>> CollectAsync(Func<string?, CancellationToken, Task<InvoicePage>> fetch, CancellationToken ct, int minSamples = 1, Func<Task>? beforeSampling = null)
    {
        int? best = null; var samples = 0; var sawBoth = false;
        async Task<(InvoicePage Page, bool Higher)> FetchAsync(string? cursor, bool sampleOnly = false)
        {
            for (var low = 0; ; low++)
            {
                ct.ThrowIfCancellationRequested(); var page = await fetch(cursor, ct); samples++;
                if (page.Total < 0) throw new InvalidDataException("Tổng kết quả do cổng trả về không hợp lệ.");
                if (page.Total != best && page.Total.HasValue && best.HasValue) sawBoth = true;
                if (sampleOnly || !(page.Total < best))
                {
                    var higher = page.Total > best;
                    if (higher || best == null) best = page.Total;
                    return (page, higher);
                }
                if (low >= MaxLowRetries) throw new InvalidDataException("Cổng liên tục trả tổng kết quả thấp hơn lần trước; chưa xác minh đủ hóa đơn.");
            }
        }
        while (true)
        {
            var invoices = new List<InvoiceMetadata>(); var ids = new HashSet<string>(); var cursors = new HashSet<string>();
            string? cursor = null; var restart = false;
            while (!restart)
            {
                var (page, higher) = await FetchAsync(cursor);
                if (higher && cursor != null) { restart = true; break; }
                foreach (var item in page.Invoices)
                {
                    if (string.IsNullOrWhiteSpace(item.Id) || !ids.Add(item.Id)) throw new InvalidDataException("Trang tra cứu có hóa đơn trùng/thiếu định danh; chưa xác minh đủ kết quả.");
                    invoices.Add(item);
                }
                if (invoices.Count > best) throw new InvalidDataException("Số hóa đơn vượt tổng do cổng trả về.");
                // Trang cuối có thể vẫn trả cursor; đủ total là điểm dừng chắc chắn.
                if (page.EndVerified || invoices.Count == best)
                {
                    if (best.HasValue && invoices.Count != best) throw new InvalidDataException("Kết thúc phân trang nhưng chưa đủ tổng hóa đơn.");
                    if (!sawBoth && samples < minSamples && beforeSampling != null) await beforeSampling();
                    while (!restart && !sawBoth && samples < minSamples) restart = (await FetchAsync(null, sampleOnly: true)).Higher;
                    if (!restart) return invoices;
                    break;
                }
                if (string.IsNullOrEmpty(page.NextCursor) || page.Invoices.Count == 0 || !cursors.Add(page.NextCursor)) throw new InvalidDataException("Cursor phân trang thiếu hoặc lặp; chưa thể xác nhận tải hết hóa đơn.");
                cursor = page.NextCursor;
            }
        }
    }
}
