using Auth.Infrastructure.Identity;

namespace Auth.UnitTests.Identity;

public sealed class EmailNormalizerTests
{
    [Theory]
    [InlineData("  Anna.K@Example.COM ", "anna.k@example.com")]
    [InlineData("anna.k@example.com", "anna.k@example.com")]
    [InlineData("ANNA.K@EXAMPLE.COM", "anna.k@example.com")]
    [InlineData("\tBen@Example.com\n", "ben@example.com")]
    [Trait("AC", "US-4/S2")]
    public void Normalize_Email_TrimsAndLowerCases(string input, string expected)
    {
        EmailNormalizer.Normalize(input).ShouldBe(expected);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [Trait("AC", "US-4/S2")]
    public void Normalize_MissingEmail_ReturnsEmptyString(string? input)
    {
        EmailNormalizer.Normalize(input).ShouldBeEmpty();
    }
}
