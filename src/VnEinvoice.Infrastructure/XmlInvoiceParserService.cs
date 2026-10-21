using System.Globalization;
using System.Security.Cryptography;
using System.Xml;
using System.Xml.Linq;
using VnEinvoice.Application;
using VnEinvoice.Core.Models;

namespace VnEinvoice.Infrastructure;

public sealed class XmlInvoiceParserService : IXmlInvoiceParser
{
    public StoredInvoice Parse(byte[] bytes, AccountProfile account)
    {
        using var stream = new MemoryStream(bytes, false);
        using var reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 20 * 1024 * 1024 });
        var xml = XDocument.Load(reader);
        var roots = xml.Descendants().Where(e => e.Name.LocalName == "DLHDon").ToList();
        if (roots.Count != 1) throw new InvalidDataException("Chỉ hỗ trợ XML chứa đúng một DLHDon; schema này chưa được hỗ trợ.");
        var root = roots[0];
        var general = Child(root, "TTChung") ?? throw new InvalidDataException("Thiếu TTChung.");
        var version = Text(general, "PBan");
        if (version is not ("2.0.0" or "2.0.1" or "2.1.0")) throw new InvalidDataException("Phiên bản XML chưa được hỗ trợ: " + (version.Length == 0 ? "thiếu PBan" : version));
        var content = Child(root, "NDHDon") ?? throw new InvalidDataException("Thiếu NDHDon.");
        var seller = Child(content, "NBan"); var buyer = Child(content, "NMua"); var totals = Child(content, "TToan");
        var warnings = new List<string>();
        var missing = new List<string>();
        var itemIndex = -1;
        var currency = Text(general, "DVTTe");
        if (currency.Length == 0) warnings.Add("Thiếu đơn vị tiền tệ DVTTe.");
        else if (currency != "VND") throw new InvalidDataException("MVP chỉ tổng hợp hóa đơn VND. Hóa đơn ngoại tệ cần quy trình tỷ giá được xác minh.");
        decimal Number(XElement? parent, string field, bool required = false)
        {
            var text = Text(parent, field);
            if (text.Length == 0)
            {
                missing.Add(itemIndex < 0 ? field : $"Items.{itemIndex}.{field}");
                if (required) warnings.Add("Thiếu " + field);
                return 0; // Core keeps its existing decimal contract; MissingFields preserves absence for UI/export.
            }
            if (!decimal.TryParse(text, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value))
                throw new InvalidDataException("Số không hợp lệ tại " + field + ". XML phải dùng dấu chấm thập phân, không có dấu phân nhóm.");
            return value;
        }
        var d = new InvoiceDetail
        {
            AccountId = account.Id, SellerName = Text(seller, "Ten"), SellerTaxCode = Text(seller, "MST"), SellerAddress = Text(seller, "DChi"),
            BuyerName = Text(buyer, "Ten"), BuyerTaxCode = Text(buyer, "MST"), BuyerAddress = Text(buyer, "DChi"),
            InvoiceNumber = Text(general, "SHDon"), InvoiceSymbol = Text(general, "KHHDon"), InvoiceTemplate = Text(general, "KHMSHDon"),
            SubTotal = Number(totals, "TgTCThue", true), TaxAmount = Number(totals, "TgTThue", true), GrandTotal = Number(totals, "TgTTTBSo", true)
        };
        if (d.InvoiceNumber.Length == 0 || d.InvoiceSymbol.Length == 0 || d.SellerTaxCode.Length == 0) throw new InvalidDataException("Thiếu số hóa đơn, ký hiệu hoặc MST người bán.");
        if (!DateTime.TryParseExact(Text(general, "NLap"), ["yyyy-MM-dd", "yyyy-MM-ddTHH:mm:ss", "yyyy-MM-ddTHH:mm:ssK"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)) throw new InvalidDataException("Ngày lập XML thiếu hoặc không hợp lệ.");
        d.IssueDate = date.Date;
        // HKD/cá nhân: XML có thể ghi số định danh 12 số thay cho MST.
        bool Self(string code) => code.Length > 0 && (code == account.TaxCode || code == account.IdentityCode);
        if (!Self(d.SellerTaxCode) && !Self(d.BuyerTaxCode)) throw new InvalidDataException("MST doanh nghiệp đang chọn không khớp người bán/người mua trong XML.");
        if (Self(d.SellerTaxCode) && Self(d.BuyerTaxCode)) throw new InvalidDataException("MST người bán và người mua trùng nhau; cần kiểm tra hướng hóa đơn.");
        var relation = Child(general, "TTHDLQuan");
        if (relation is not null)
        {
            d.RelatedInvoiceKey = string.Join("|", new[] { "KHMSHDCLQuan", "KHHDCLQuan", "SHDCLQuan", "NLHDCLQuan" }.Select(n => Text(relation, n)));
            d.Status = Text(relation, "TCHDon") switch { "1" => InvoiceLifecycleStatus.Replaced, "2" => InvoiceLifecycleStatus.Adjusted, _ => InvoiceLifecycleStatus.Unknown };
            warnings.Add("Hóa đơn liên quan/thay thế/điều chỉnh: cần đối soát trước khi cộng tổng.");
        }
        // XML alone cannot establish current portal lifecycle (e.g. subsequent cancellation).
        else warnings.Add("Chưa xác minh tình trạng hóa đơn trên cổng Thuế.");
        var items = Child(content, "DSHHDVu")?.Elements().Where(e => e.Name.LocalName == "HHDVu") ?? [];
        foreach (var item in items)
        {
            itemIndex++;
            var characteristic = Text(item, "TChat");
            var amount = Number(item, "ThTien", true);
            var vat = Number(item, "TThue");
            if (characteristic == "3") { amount = -Math.Abs(amount); vat = -Math.Abs(vat); }
            if (characteristic is not ("1" or "2" or "3" or "4")) warnings.Add("Tính chất dòng hàng chưa được hỗ trợ: " + characteristic);
            var parsed = new InvoiceItem
            {
                LineNumber = int.TryParse(Text(item, "STT"), out var n) ? n : d.Items.Count + 1,
                ProductCode = Text(item, "MHHDVu"), ProductName = Text(item, "THHDVu"), Unit = Text(item, "DVTinh"),
                Quantity = Number(item, "SLuong"), UnitPrice = Number(item, "DGia"), TaxRate = Text(item, "TSuat"), TotalAmount = amount, TaxAmount = vat
            };
            if (Text(item, "TThue").Length == 0) warnings.Add("Thiếu thuế dòng " + parsed.LineNumber + ".");
            if (parsed.TaxRate.Length == 0) warnings.Add("Thiếu thuế suất dòng " + parsed.LineNumber);
            d.Items.Add(parsed);
        }
        if (d.Items.Count == 0) warnings.Add("Không có dòng hàng hóa.");
        if (Math.Abs(d.Items.Sum(i => i.TotalAmount) - d.SubTotal) > 1m) warnings.Add("Tổng tiền hàng lệch chi tiết quá 1 đồng.");
        if (Math.Abs(d.Items.Sum(i => i.TaxAmount) - d.TaxAmount) > 1m) warnings.Add("Tổng thuế lệch chi tiết quá 1 đồng.");
        if (Math.Abs(d.SubTotal + d.TaxAmount - d.GrandTotal) > 1m) warnings.Add("Tổng thanh toán lệch tiền hàng + thuế quá 1 đồng.");
        return new StoredInvoice { Detail = d, Direction = Self(d.SellerTaxCode) ? InvoiceDirection.Outgoing : InvoiceDirection.Incoming, Hash = Convert.ToHexString(SHA256.HashData(bytes)), Schema = "DLHDon/" + version, ReviewReason = string.Join(" ", warnings.Distinct()), MissingFields = missing };
    }
    private static XElement? Child(XElement? e, string name) => e?.Elements().SingleOrDefault(c => c.Name.LocalName == name);
    private static string Text(XElement? e, string name) => Child(e, name)?.Value.Trim() ?? "";
}
