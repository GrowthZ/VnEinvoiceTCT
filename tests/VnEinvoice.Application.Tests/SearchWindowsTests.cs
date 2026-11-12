using Xunit;

namespace VnEinvoice.Application.Tests;

public sealed class SearchWindowsTests
{
    private static string Show(IEnumerable<SearchWindow> plan) => string.Join(" ", plan.Select(w => $"{w.Start:dd/MM}-{w.End:dd/MM}{(w.Reused ? "*" : "")}"));

    [Fact]
    public void Plan_NoReuse_ConsecutiveTenDayWindows_FewestCaptchas()
    {
        // Quý 3: 92 ngày → 10 kỳ (chia theo tháng 1–10/11–20/21–31 sẽ tốn 11–12 kỳ vì kỳ 21–31 dài 11 ngày).
        var quarter = SearchWindows.Plan(new(2026, 7, 1), new(2026, 9, 30), [], 10);
        Assert.Equal(10, quarter.Count);
        Assert.All(quarter, w => Assert.InRange(w.End.DayNumber - w.Start.DayNumber + 1, 1, 10));
        Assert.Equal("01/07-10/07 11/07-20/07 21/07-30/07 31/07-09/08", Show(quarter.Take(4)));
        Assert.Equal("29/09-30/09", Show(quarter.TakeLast(1)));
        Assert.Equal(37, SearchWindows.Plan(new(2026, 1, 1), new(2026, 12, 31), [], 10).Count);
        Assert.Equal("05/07-05/07", Show(SearchWindows.Plan(new(2026, 7, 5), new(2026, 7, 5), [], 10)));
        Assert.Empty(SearchWindows.Plan(new(2026, 7, 6), new(2026, 7, 5), [], 10));
    }

    [Fact]
    public void Plan_ReusesWindowsInsideRange_AndCoversGapsWithFewestNewWindows()
    {
        (DateOnly, DateOnly)[] done = [(new(2026, 7, 1), new(2026, 7, 10)), (new(2026, 7, 11), new(2026, 7, 20)), (new(2026, 6, 25), new(2026, 7, 4)), (new(2026, 7, 25), new(2026, 8, 3))];

        // Tháng 7: dùng lại 01–10, 11–20; 21–31 phải tra (2 kỳ); kỳ 25/07–03/08 vượt khỏi khoảng nên không dùng.
        Assert.Equal("01/07-10/07* 11/07-20/07* 21/07-30/07 31/07-31/07", Show(SearchWindows.Plan(new(2026, 7, 1), new(2026, 7, 31), done, 10)));
        // Kỳ mới được cắt ngắn để khớp kỳ đã có: 1 kỳ phải tra thay vì 3 nếu chia đều từ 28/06.
        Assert.Equal("28/06-30/06 01/07-10/07* 11/07-20/07*", Show(SearchWindows.Plan(new(2026, 6, 28), new(2026, 7, 20), done, 10)));
    }
}
