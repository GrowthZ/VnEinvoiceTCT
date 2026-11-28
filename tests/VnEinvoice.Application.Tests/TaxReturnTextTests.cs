using Xunit;

namespace VnEinvoice.Application.Tests;

public sealed class TaxReturnTextTests
{
    [Theory]
    // Cột "Tờ khai" của trang Tra cứu hồ sơ đã nộp trên dịch vụ công (28/11/2026): "mã - tên".
    [InlineData("04/GTGT - TỜ KHAI THUẾ GIÁ TRỊ GIA TĂNG mẫu số 04/GTGT (TT80/2021)", "04/GTGT")]
    [InlineData("GDNGHNT26 - VĂN BẢN ĐỀ NGHỊ GIA HẠN NỘP THUẾ VÀ TIỀN THUÊ ĐẤT (NĐ số 245/2026/NĐ-CP)", "GDNGHNT26")]
    [InlineData("05/KK-TNCN - Tờ khai khấu trừ thuế thu nhập cá nhân (TT80)", "05/KK-TNCN")]
    // Tên tờ khai của Thuế điện tử (bản tra cứu cũ): "mã-tên".
    [InlineData("04/GTGT-TỜ KHAI THUẾ GIÁ TRỊ GIA TĂNG (TT80/2021)", "04/GTGT")]
    [InlineData("05/QTT-TNCN-TỜ KHAI QUYẾT TOÁN THUẾ THU NHẬP CÁ NHÂN (TT80/2021)", "05/QTT-TNCN")]
    [InlineData("TT133_VuaVaNho_LT_B01a-Bộ báo cáo tài chính dành cho doanh nghiệp vừa và nhỏ", "TT133_VuaVaNho_LT_B01a")]
    [InlineData("B01A-TM_TT133-Thuyết minh báo cáo tài chính", "B01A-TM_TT133")]
    [InlineData("Tờ khai không có mã", "Tờ khai không có mã")]
    [InlineData("Tờ khai - không có mã", "Tờ khai - không có mã")]
    [InlineData("01/LPMB", "01/LPMB")]
    public void FormCode_TakesAsciiCodeBeforeVietnameseTitle(string name, string code) => Assert.Equal(code, TaxReturnText.FormCode(name));

    [Theory]
    // Mặc định là tháng đầu của quý hiện tại (hạn nộp tờ khai quý trước).
    [InlineData("2026-11-28", "2026-10-01", "2026-10-31")]
    [InlineData("2026-10-01", "2026-10-01", "2026-10-31")]
    [InlineData("2026-03-31", "2026-01-01", "2026-01-31")]
    [InlineData("2026-04-15", "2026-04-01", "2026-04-30")]
    [InlineData("2026-09-30", "2026-07-01", "2026-07-31")]
    public void DefaultSearchMonth_IsFirstMonthOfCurrentQuarter(string today, string from, string to) =>
        Assert.Equal((DateOnly.Parse(from), DateOnly.Parse(to)), TaxReturnText.DefaultSearchMonth(DateOnly.Parse(today)));

    [Fact]
    public void MonthEnd_FitsPortalRangeLimit()
    {
        Assert.Equal(new DateOnly(2028, 2, 29), TaxReturnText.MonthEnd(new(2028, 2, 10)));
        Assert.Equal(new DateOnly(2026, 2, 28), TaxReturnText.MonthEnd(new(2026, 2, 1)));
        // Cổng cho tối đa 30 ngày (đến − từ): từ đầu tháng tới cuối tháng luôn hợp lệ.
        for (var month = 1; month <= 12; month++)
        {
            var from = new DateOnly(2026, month, 1);
            Assert.True(TaxReturnText.MonthEnd(from).DayNumber - from.DayNumber <= TaxReturnText.MaxSearchDays);
        }
    }
}
