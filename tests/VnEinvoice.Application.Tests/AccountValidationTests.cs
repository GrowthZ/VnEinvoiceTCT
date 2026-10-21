using VnEinvoice.Core.Models;
using Xunit;

namespace VnEinvoice.Application.Tests;

public sealed class AccountValidationTests
{
    [Theory]
    [InlineData("0100000001", true)]
    [InlineData("0100000001-001", true)]
    [InlineData("", false)]
    [InlineData("010000001", false)]
    [InlineData("0100000001001", false)]
    [InlineData("0100000001-01", false)]
    [InlineData("abcdefghij", false)]
    public void IsTaxCode_ChecksStructure(string taxCode, bool expected)
    {
        Assert.Equal(expected, AccountValidation.IsTaxCode(taxCode));
    }

    [Fact]
    public void Validate_TrimsTaxCodeAndBusinessName()
    {
        var account = new AccountProfile { TaxCode = " 0100000001 ", BusinessName = " Test company " };

        AccountValidation.Validate(account);

        Assert.Equal("0100000001", account.TaxCode);
        Assert.Equal("Test company", account.BusinessName);
    }

    [Theory]
    [InlineData("bad", "Test company")]
    [InlineData("0100000001", "   ")]
    public void Validate_InvalidAccount_Throws(string taxCode, string name)
    {
        var account = new AccountProfile { TaxCode = taxCode, BusinessName = name };

        Assert.Throws<InvalidDataException>(() => AccountValidation.Validate(account));
    }

    [Fact]
    public void Validate_EmptyAccountId_Throws()
    {
        var account = new AccountProfile { Id = Guid.Empty, TaxCode = "0100000001", BusinessName = "Test company" };

        Assert.Throws<InvalidDataException>(() => AccountValidation.Validate(account));
    }
}
