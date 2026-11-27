using Xunit;

namespace VnEinvoice.Application.Tests;

public sealed class TaxReturnTextTests
{
    [Theory]
    // Tên tờ khai đúng như cột "Tờ khai/Phụ lục" của trang Tra cứu tờ khai (28/11/2026).
    [InlineData("04/GTGT-TỜ KHAI THUẾ GIÁ TRỊ GIA TĂNG (TT80/2021)", "04/GTGT")]
    [InlineData("05/KK-TNCN-Tờ khai khấu trừ thuế thu nhập cá nhân (TT80)", "05/KK-TNCN")]
    [InlineData("05/QTT-TNCN-TỜ KHAI QUYẾT TOÁN THUẾ THU NHẬP CÁ NHÂN (TT80/2021)", "05/QTT-TNCN")]
    [InlineData("TT133_VuaVaNho_LT_B01a-Bộ báo cáo tài chính dành cho doanh nghiệp vừa và nhỏ", "TT133_VuaVaNho_LT_B01a")]
    [InlineData("B01A-TM_TT133-Thuyết minh báo cáo tài chính", "B01A-TM_TT133")]
    [InlineData("GDNGHNT_2025-Giấy đề nghị gia hạn nộp thuế và tiền thuê đất", "GDNGHNT_2025")]
    [InlineData("Tờ khai không có mã", "Tờ khai không có mã")]
    [InlineData("01/LPMB", "01/LPMB")]
    public void FormCode_TakesAsciiCodeBeforeVietnameseTitle(string name, string code) => Assert.Equal(code, TaxReturnText.FormCode(name));

    [Fact]
    public void SearchWindows_SplitsIntoAtMostOneYear_LikePortalCheck()
    {
        // Cổng: yyyyMMdd(đến) − yyyyMMdd(từ) ≤ 10000, tức tối đa tới ngày liền trước cùng ngày năm sau.
        Assert.Equal([(new DateOnly(2025, 1, 1), new DateOnly(2025, 12, 31))], TaxReturnText.SearchWindows(new(2025, 1, 1), new(2025, 12, 31)));
        Assert.Equal([(new DateOnly(2025, 1, 1), new DateOnly(2025, 12, 31)), (new DateOnly(2026, 1, 1), new DateOnly(2026, 11, 28))],
            TaxReturnText.SearchWindows(new(2025, 1, 1), new(2026, 11, 28)));
        Assert.Equal([(new DateOnly(2024, 2, 29), new DateOnly(2025, 2, 27)), (new DateOnly(2025, 2, 28), new DateOnly(2025, 3, 1))],
            TaxReturnText.SearchWindows(new(2024, 2, 29), new(2025, 3, 1)));
        Assert.Equal([(new DateOnly(2026, 5, 5), new DateOnly(2026, 5, 5))], TaxReturnText.SearchWindows(new(2026, 5, 5), new(2026, 5, 5)));
        Assert.Empty(TaxReturnText.SearchWindows(new(2026, 5, 6), new(2026, 5, 5)));
        foreach (var (from, to) in TaxReturnText.SearchWindows(new(2020, 3, 15), new(2026, 11, 28)))
            Assert.True(int.Parse(to.ToString("yyyyMMdd")) - int.Parse(from.ToString("yyyyMMdd")) <= 10000);
    }
}
