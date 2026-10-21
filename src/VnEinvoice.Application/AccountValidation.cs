using System.Text.RegularExpressions;
using VnEinvoice.Core.Models;

namespace VnEinvoice.Application;

public static partial class AccountValidation
{
    // Validate structure only; registration/active status requires an authoritative portal.
    [GeneratedRegex(@"^[0-9]{10}(-[0-9]{3})?$")]
    private static partial Regex TaxCodePattern();
    public static bool IsTaxCode(string value) => TaxCodePattern().IsMatch(value);
    public static void Validate(AccountProfile account)
    {
        account.TaxCode = account.TaxCode.Trim();
        account.BusinessName = account.BusinessName.Trim();
        if (!IsTaxCode(account.TaxCode)) throw new InvalidDataException("MST phải có 10 chữ số hoặc 10 chữ số-3 chữ số chi nhánh.");
        if (account.BusinessName.Length == 0) throw new InvalidDataException("Vui lòng nhập tên doanh nghiệp.");
        if (account.Id == Guid.Empty) throw new InvalidDataException("Mã doanh nghiệp không hợp lệ.");
    }
}
