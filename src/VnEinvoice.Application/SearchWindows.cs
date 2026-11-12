namespace VnEinvoice.Application;

public sealed record SearchWindow(DateOnly Start, DateOnly End, bool Reused);
public static class SearchWindows
{
    /// <summary>
    /// Chia [from, to] thành các kỳ tra cứu sao cho số kỳ phải gọi cổng là ít nhất: mỗi kỳ mới dài tối đa maxDays ngày
    /// (HĐ máy tính tiền: 10 ngày, mỗi kỳ tốn ít nhất một CAPTCHA). Kỳ trong reusable (đã tải đủ trước đó) nằm trọn trong khoảng
    /// thì dùng lại, không tốn CAPTCHA. Không có kỳ dùng lại thì kết quả là các kỳ liền nhau từ from, kỳ cuối có thể ngắn hơn.
    /// </summary>
    public static IReadOnlyList<SearchWindow> Plan(DateOnly from, DateOnly to, IEnumerable<(DateOnly Start, DateOnly End)> reusable, int maxDays)
    {
        if (from > to) return [];
        ArgumentOutOfRangeException.ThrowIfLessThan(maxDays, 1);
        var n = to.DayNumber - from.DayNumber + 1;
        var reusableEnds = reusable.Where(w => w.Start >= from && w.End <= to && w.Start <= w.End)
            .GroupBy(w => w.Start.DayNumber - from.DayNumber).ToDictionary(g => g.Key, g => g.Select(w => w.End.DayNumber - from.DayNumber).ToList());
        // cost[d] = số kỳ mới ít nhất để phủ ngày d..n-1 (quy hoạch động từ cuối về đầu).
        var cost = new int[n + 1]; var choice = new (int End, bool Reused)[n];
        for (var d = n - 1; d >= 0; d--)
        {
            cost[d] = int.MaxValue;
            // Kỳ dài trước: hòa thì giữ kỳ dài nhất, nên không có kỳ dùng lại thì ra đúng các kỳ maxDays ngày liền nhau.
            for (var e = Math.Min(n - 1, d + maxDays - 1); e >= d; e--)
                if (1 + cost[e + 1] < cost[d]) { cost[d] = 1 + cost[e + 1]; choice[d] = (e, false); }
            if (reusableEnds.TryGetValue(d, out var ends))
                foreach (var e in ends) if (cost[e + 1] <= cost[d]) { cost[d] = cost[e + 1]; choice[d] = (e, true); }
        }
        var plan = new List<SearchWindow>();
        for (var d = 0; d < n; d = choice[d].End + 1) plan.Add(new(from.AddDays(d), from.AddDays(choice[d].End), choice[d].Reused));
        return plan;
    }
}
