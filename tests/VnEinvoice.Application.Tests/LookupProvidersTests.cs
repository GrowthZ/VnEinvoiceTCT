using System.Text;
using Xunit;

namespace VnEinvoice.Application.Tests;

public sealed class LookupProvidersTests
{
    private static InvoiceLookupData Data(string provider, string seller, params (string Key, string Value)[] fields) =>
        new(provider, seller, fields.Select(f => new KeyValuePair<string, string>(f.Key, f.Value)));

    [Fact]
    public void Plan_PicksProviderByTaxCode_AndLookupCodeByFieldPriority()
    {
        // Tên trường đúng như hóa đơn thật (MSTTCGP 0106026495-001 là chi nhánh của M-Invoice).
        var minvoice = LookupProviders.Plan(Data("0106026495-001", "0100000001", ("Mã tra cứu", "ABC123+/ XYZ")));
        Assert.Equal("minvoice", minvoice.Request!.Provider.Key);
        Assert.Equal("https://tracuuhoadon.minvoice.com.vn/?mst=0100000001&sbm=ABC123%2B%2F%20XYZ", minvoice.Request.StartUrl.AbsoluteUri);

        var viettel = LookupProviders.Plan(Data("0100109106", "0100000001", ("Mã tra cứu", "khac"), ("Mã số bí mật", "SECRET1")));
        Assert.Equal(("viettel", "SECRET1"), (viettel.Request!.Provider.Key, viettel.Request.Code));

        var vnpt = LookupProviders.Plan(Data("0100684378", "0100000001", ("Extra1", "18"), ("MaTimKiem", "123"), ("Fkey", "8RDA*")));
        Assert.Equal(("vnpt", "8RDA*"), (vnpt.Request!.Provider.Key, vnpt.Request.Code));
        Assert.Equal("https://tracuuhoadon.vnpt-invoice.com.vn/", vnpt.Request.StartUrl.AbsoluteUri);
    }

    [Fact]
    public void Plan_ExplainsWhyInvoiceCannotBeLookedUp()
    {
        Assert.Equal("Hóa đơn không ghi nhà cung cấp (MSTTCGP)", LookupProviders.Plan(Data("", "0100000001", ("Mã tra cứu", "X"))).Reason);
        Assert.Equal("Chưa hỗ trợ NCC có MST 0100000009", LookupProviders.Plan(Data("0100000009", "0100000001", ("Mã tra cứu", "X"))).Reason);
        Assert.Equal("Hóa đơn M-Invoice không có mã tra cứu", LookupProviders.Plan(Data("0106026495", "0100000001", ("Mã tra cứu", "  "))).Reason);
        Assert.Equal("Thiếu MST người bán", LookupProviders.Plan(Data("0106026495", "", ("Mã tra cứu", "X"))).Reason);
    }

    [Fact]
    public void Find_FallsBackToHttpsLookupLinkHost_WhenProviderTaxCodeMissing()
    {
        Assert.Equal("viettel", LookupProviders.Find(Data("", "0100000001", ("Link tra cứu người bán", "https://vinvoice.viettel.vn/utilities/invoice-search")))!.Key);
        Assert.Null(LookupProviders.Find(Data("", "0100000001", ("Link tra cứu", "http://vinvoice.viettel.vn/x"))));
        Assert.Null(LookupProviders.Find(Data("", "0100000001", ("Link tra cứu", "https://vinvoice.viettel.vn.attacker.example/x"))));
    }

    [Fact]
    public void LookupData_MatchesFieldNamesIgnoringCaseSpacesAndUnicodeForm()
    {
        // "Mã tra cứu" dạng tổ hợp (NFD) như một số phần mềm xuất XML.
        var data = Data("x", "y", ("MÃ TRA CỨU".Normalize(NormalizationForm.FormD), "A1"), ("Ma_Tim_Kiem", "B2"));
        Assert.Equal("A1", data.Field(["mã tra cứu"]));
        Assert.Equal("B2", data.Field(["Không có", "MaTimKiem"]));
        Assert.Null(data.Field(["Fkey"]));
    }

    [Fact]
    public void IsInvoicePdf_RequiresProviderHostPdfContentAndKnownPath()
    {
        var pdf = Encoding.ASCII.GetBytes("%PDF-1.7\n" + new string('x', 100));
        var viettel = LookupProviders.All.Single(p => p.Key == "viettel");
        var vnpt = LookupProviders.All.Single(p => p.Key == "vnpt");
        Assert.True(LookupProviders.IsInvoicePdf(viettel, new("https://vinvoice.viettel.vn/api/services/einvoicequery/sync/utility/downloadPDF?taxCode=1"), pdf));
        Assert.False(LookupProviders.IsInvoicePdf(viettel, new("https://vinvoice.viettel.vn/assets/huong-dan.pdf"), pdf)); // PDF khác của NCC
        Assert.False(LookupProviders.IsInvoicePdf(viettel, new("https://evil.example/utility/downloadPDF"), pdf));
        Assert.False(LookupProviders.IsInvoicePdf(viettel, new("https://vinvoice.viettel.vn/utility/downloadPDF"), Encoding.ASCII.GetBytes("<html>" + new string('x', 100))));
        Assert.True(LookupProviders.IsInvoicePdf(vnpt, new("https://0100000001-tt78.vnpt-invoice.com.vn/HomeNoLogin/downloadPDF?x=1"), pdf)); // subdomain theo MST người bán
        Assert.True(LookupProviders.IsInvoicePdf(viettel, new("blob:https://vinvoice.viettel.vn/2f9c"), pdf));
        Assert.False(LookupProviders.IsInvoicePdf(viettel, new("blob:https://evil.example/2f9c"), pdf));
    }

    [Fact]
    public void Registry_EveryProviderHasStartUrlOnOwnHostAndAFormToFill()
    {
        foreach (var provider in LookupProviders.All)
        {
            var request = LookupProviders.Plan(Data(provider.TaxCodes[0], "0100000001", (provider.CodeFields[0], "CODE"))).Request!;
            Assert.Equal(provider, request.Provider);
            Assert.Equal("https", request.StartUrl.Scheme);
            Assert.True(provider.OwnsHost(request.StartUrl.Host));
            Assert.NotEmpty(LookupProviders.Form(request).Fields);
        }
    }
}
