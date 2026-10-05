using Auth.Infrastructure.Audit;

namespace Auth.UnitTests.Audit;

public sealed class EmailMaskerTests
{
    [Theory]
    [InlineData("anna.k@example.com", "a***@example.com")]
    [InlineData("  Anna.K@Example.com ", "A***@Example.com")]
    [InlineData("b@x.io", "b***@x.io")]
    [InlineData("o'brien@example.org", "o***@example.org")]
    [Trait("AC", "US-10/S2")]
    public void Mask_Address_KeepsFirstCharacterAndDomain(string email, string expected)
    {
        EmailMasker.Mask(email).ShouldBe(expected);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("no-at-sign")]
    [InlineData("@example.com")]
    [InlineData("anna@")]
    [Trait("AC", "US-10/S2")]
    public void Mask_NotAnAddress_ReturnsOnlyTheMask(string? email)
    {
        EmailMasker.Mask(email).ShouldBe("***");
    }

    [Fact]
    [Trait("AC", "US-10/S2")]
    public void Mask_Address_NeverContainsTheFullLocalPart()
    {
        EmailMasker.Mask("anna.k@example.com").ShouldNotContain("anna.k");
    }
}
