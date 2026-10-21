using VnEinvoice.Desktop;
using Xunit;

namespace VnEinvoice.Integration.Tests;

[Trait("Category", "Integration")]
public class AppLoginTests
{
    [Fact]
    public void OnlyExplicitOkLetsUserIn()
    {
        Assert.Null(AppLogin.Verdict("""{"ok":true,"message":""}"""));
        Assert.Equal("Tài khoản đã hết hạn.", AppLogin.Verdict("""{"ok":false,"message":"Tài khoản đã hết hạn."}"""));
        Assert.NotNull(AppLogin.Verdict("{}"));
        Assert.NotNull(AppLogin.Verdict("""{"ok":"true"}"""));
        Assert.NotNull(AppLogin.Verdict("<html>Google Apps Script error</html>"));
    }
}
