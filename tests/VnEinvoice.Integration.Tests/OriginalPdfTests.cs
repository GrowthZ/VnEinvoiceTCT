using System.IO;
using System.Text;
using System.Text.Json;
using System.Xml;
using PdfSharp.Pdf;
using VnEinvoice.Application;
using VnEinvoice.Infrastructure;
using Xunit;

namespace VnEinvoice.Integration.Tests;

[Trait("Category", "Integration")]
public sealed class OriginalPdfTests
{
    [Fact]
    public void FromXml_ReadsProviderSellerAndAllExtraInfoBlocks()
    {
        // Dạng DLHDon TT78: MSTTCGP trong TTChung; TTKhac ở TTChung và NDHDon; có namespace.
        var xml = Encoding.UTF8.GetBytes("""
            <HDon xmlns="http://example.invalid/hd"><DLHDon><TTChung><PBan>2.1.0</PBan><MSTTCGP>0106026495-001</MSTTCGP>
            <TTKhac><TTin><TTruong>Mã tra cứu</TTruong><KDLieu>string</KDLieu><DLieu>BD12E6</DLieu></TTin></TTKhac></TTChung>
            <NDHDon><NBan><Ten>Bên bán</Ten><MST>0100000001</MST></NBan><NMua><MST>0100000002</MST></NMua>
            <TTKhac><TTin><TTruong>Link tra cứu</TTruong><DLieu>https://tracuuhoadon.minvoice.com.vn/</DLieu></TTin><TTin><TTruong></TTruong><DLieu>bỏ</DLieu></TTin></TTKhac></NDHDon></DLHDon></HDon>
            """);

        var data = InvoiceLookupReader.FromXml(xml);

        Assert.Equal(("0106026495-001", "0100000001"), (data.ProviderTaxCode, data.SellerTaxCode));
        Assert.Equal("BD12E6", data.Field(["Mã tra cứu"]));
        Assert.Equal(2, data.Fields.Count);
        Assert.Equal("minvoice", LookupProviders.Plan(data).Request!.Provider.Key);
        Assert.Throws<XmlException>(() => InvoiceLookupReader.FromXml(Encoding.UTF8.GetBytes("<!DOCTYPE x [<!ENTITY e SYSTEM 'file:///c:/windows/win.ini'>]><x>&e;</x>")));
    }

    [Fact]
    public void FromPortalJson_ReadsTtkhacArraysLikePortalDetail()
    {
        using var doc = JsonDocument.Parse("""
            {"msttcgp":"0100109106","nbmst":"0100000001",
             "ttkhac":[{"ttruong":"Mã số bí mật","kdlieu":"string","dlieu":"NHXV"}],
             "cttkhac":[{"ttruong":"Link tra cứu người bán","dlieu":"https://vinvoice.viettel.vn/utilities/invoice-search"}],
             "nbttkhac":null,"ttttkhac":[{"ttruong":"Extra9","dlieu":123}]}
            """);

        var data = InvoiceLookupReader.FromPortalJson(doc.RootElement);

        Assert.Equal(("0100109106", "0100000001"), (data.ProviderTaxCode, data.SellerTaxCode));
        Assert.Equal("NHXV", data.Field(["Mã số bí mật"]));
        Assert.Equal("123", data.Field(["Extra9"]));
        Assert.Equal(("viettel", "NHXV"), (LookupProviders.Plan(data).Request!.Provider.Key, LookupProviders.Plan(data).Request!.Code));
    }

    [Fact]
    public async Task Store_SavesValidPdfOnceWithSource_AndRejectsInvalidOrChangedFiles()
    {
        var root = Path.Combine(Path.GetTempPath(), "VnEinvoiceTests", Guid.NewGuid().ToString("N"));
        try
        {
            var path = OriginalPdfStore.PathFor(root, "0100000002", new(2026, 7, 6), "Incoming", "0100000001", "1", "C26T/TP", "252");
            Assert.Equal(Path.Combine(root, "0100000002", "2026", "07", "Incoming", "PDF", "0100000001_1C26T_TP_252_NCC.pdf"), path);
            var pdf = Pdf();

            Assert.Equal(path, await OriginalPdfStore.SaveAsync(path, pdf, "M-Invoice • https://tracuuhoadon.minvoice.com.vn/api/Search/SearchInvoiceCaptcha", default));
            Assert.Equal(path, await OriginalPdfStore.SaveAsync(path, pdf, "lần 2", default)); // cùng nội dung: giữ nguyên
            using (var meta = JsonDocument.Parse(await File.ReadAllTextAsync(Path.ChangeExtension(path, ".source.json"))))
                Assert.StartsWith("M-Invoice", meta.RootElement.GetProperty("Source").GetString());

            await Assert.ThrowsAsync<InvalidDataException>(() => OriginalPdfStore.SaveAsync(path, Pdf(2), "khác", default)); // không ghi đè
            await Assert.ThrowsAsync<InvalidDataException>(() => OriginalPdfStore.SaveAsync(path + "x.pdf", Encoding.ASCII.GetBytes("<html>không phải pdf</html>" + new string(' ', 100)), "x", default));
            await Assert.ThrowsAsync<InvalidDataException>(() => OriginalPdfStore.SaveAsync(path + "y.pdf", Encoding.ASCII.GetBytes("%PDF-1.7 hỏng" + new string(' ', 100)), "x", default));
            Assert.Equal(2, Directory.GetFiles(Path.GetDirectoryName(path)!).Length);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    private static byte[] Pdf(int pages = 1)
    {
        using var document = new PdfDocument();
        for (var i = 0; i < pages; i++) document.AddPage();
        using var stream = new MemoryStream(); document.Save(stream); return stream.ToArray();
    }
}
