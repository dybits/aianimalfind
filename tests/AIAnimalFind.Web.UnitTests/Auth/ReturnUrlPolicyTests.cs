using AIAnimalFind.Web.Auth;

namespace AIAnimalFind.Web.UnitTests.Auth;

public sealed class ReturnUrlPolicyTests
{
    [Theory]
    [Trait("AC", "FEAT-004/US-2/S1")]
    [Trait("AC", "FEAT-004/US-4/S3")]
    [Trait("AC", "FEAT-004/US-4/S9")]
    [Trait("AC", "FEAT-004/BR-8")]
    [InlineData("/account")]
    [InlineData("/admin")]
    [InlineData("/admin?x=1")]
    [InlineData("/a/b#c")]
    [InlineData("/")]
    [InlineData("/account?tab=a%20b")]
    [InlineData("/loginx")]
    [InlineData("/login/x")]
    [InlineData("/%61ccount")]
    public void Resolve_SafeInAppPath_IsKept(string candidate)
    {
        ReturnUrlPolicy.Resolve(candidate).ShouldBe(candidate);
        ReturnUrlPolicy.IsAllowed(candidate).ShouldBeTrue();
    }

    [Theory]
    [Trait("AC", "FEAT-004/US-2/S6")]
    [Trait("AC", "FEAT-004/BR-8")]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("https://evil.example/x")]
    [InlineData("http://evil.example")]
    [InlineData("//evil.example")]
    [InlineData("///evil.example")]
    [InlineData("/\\evil")]
    [InlineData("\\\\evil")]
    [InlineData("\\evil")]
    [InlineData("javascript:alert(1)")]
    [InlineData("JaVaScRiPt:alert(1)")]
    [InlineData("data:text/html,x")]
    [InlineData("account")]
    [InlineData("evil.example/x")]
    [InlineData("/%2F%2Fevil")]
    [InlineData("/%2f/evil")]
    [InlineData("/%5Cevil")]
    [InlineData("/%5cevil")]
    [InlineData("/a\\b")]
    [InlineData("/a\tb")]
    [InlineData("/a\nb")]
    [InlineData("/a\rb")]
    [InlineData("/a\0b")]
    [InlineData("/a b")]
    [InlineData(" /account")]
    [InlineData("/account ")]
    [InlineData("/a b")]
    [InlineData("/a%00b")]
    [InlineData("/a%0Ab")]
    public void Resolve_UnsafeOrEmpty_BecomesTheDefault(string? candidate)
    {
        ReturnUrlPolicy.Resolve(candidate).ShouldBe("/account");
        ReturnUrlPolicy.IsAllowed(candidate).ShouldBeFalse();
    }

    [Theory]
    [Trait("AC", "FEAT-004/US-2/S6")]
    [InlineData(2048, true)]
    [InlineData(2049, false)]
    public void Resolve_Length_BoundaryIs2048(int length, bool allowed)
    {
        var candidate = "/" + new string('a', length - 1);

        ReturnUrlPolicy.IsAllowed(candidate).ShouldBe(allowed);
        ReturnUrlPolicy.Resolve(candidate).ShouldBe(allowed ? candidate : "/account");
    }

    [Theory]
    [Trait("AC", "FEAT-004/US-2/S1")]
    [Trait("AC", "FEAT-004/US-4/S9")]
    [InlineData("/login")]
    [InlineData("/LOGIN")]
    [InlineData("/Login/")]
    [InlineData("/login?returnUrl=%2Faccount")]
    [InlineData("/login#x")]
    [InlineData("/register")]
    [InlineData("/Register")]
    [InlineData("/account/logout")]
    [InlineData("/ACCOUNT/LOGOUT")]
    [InlineData("/account/google")]
    [InlineData("/error")]
    [InlineData("/Error/")]
    [InlineData("/%6Cogin")]
    [InlineData("/%72egister")]
    public void Resolve_DeniedPath_BecomesTheDefault(string candidate)
    {
        ReturnUrlPolicy.Resolve(candidate).ShouldBe("/account");
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-2/S1")]
    public void DeniedPaths_AreExactlyTheSignInPagesAndBffEndpoints()
    {
        ReturnUrlPolicy.DeniedPaths.OrderBy(p => p, StringComparer.Ordinal)
            .ShouldBe(["/account/google", "/account/logout", "/error", "/login", "/register"]);
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-2/S1")]
    public void Resolve_MalformedPercentEncoding_DoesNotThrow()
    {
        Should.NotThrow(() => ReturnUrlPolicy.Resolve("/a%zz%"));
        Should.NotThrow(() => ReturnUrlPolicy.Resolve("/a%E0%A4%A"));
    }
}
