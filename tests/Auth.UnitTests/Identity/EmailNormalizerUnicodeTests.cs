using Auth.Infrastructure.Identity;

namespace Auth.UnitTests.Identity;

public sealed class EmailNormalizerUnicodeTests
{
    [Theory]
    [InlineData("\uFF41\uFF4E\uFF4E\uFF41@example.com", "anna@example.com")]
    [InlineData("anna\uFF20example.com", "anna@example.com")]
    [InlineData("ANNA@\uFF25XAMPLE.com", "anna@example.com")]
    [InlineData("jose\u0301@example.com", "jos\u00E9@example.com")]
    [InlineData("jos\u00E9@example.com", "jos\u00E9@example.com")]
    [InlineData("\u00A0anna@example.com\u2003", "anna@example.com")]
    [Trait("AC", "US-4/S2")]
    public void Normalize_UnicodeVariants_FoldToOneKey(string input, string expected)
    {
        EmailNormalizer.Normalize(input).ShouldBe(expected);
    }

    [Theory]
    [InlineData("anna@example.com")]
    [InlineData("\uFF21nna@Example.com")]
    [InlineData("jose\u0301@example.com")]
    [Trait("AC", "US-4/S3")]
    public void Normalize_Twice_GivesTheSameKey(string input)
    {
        var once = EmailNormalizer.Normalize(input);

        EmailNormalizer.Normalize(once).ShouldBe(once);
    }

    [Fact]
    [Trait("AC", "US-4/S4")]
    public void Normalize_LoneSurrogate_DoesNotThrow()
    {
        Should.NotThrow(() => EmailNormalizer.Normalize("a\uD800@example.com"));
    }

    [Theory]
    [InlineData("anna\u200B@example.com")]
    [InlineData("anna\u200D@example.com")]
    [InlineData("\u202Eanna@example.com")]
    [InlineData("an\u2066na@example.com")]
    [InlineData("anna\u0000@example.com")]
    [InlineData("an\tna@example.com")]
    [InlineData("an na@example.com")]
    [InlineData("anna\u2028@example.com")]
    [InlineData("a\uD800@example.com")]
    [InlineData("a\uE000@example.com")]
    [Trait("AC", "US-4/S4")]
    public void ContainsInvisibleOrControlCharacters_Found(string text)
    {
        EmailNormalizer.ContainsInvisibleOrControlCharacters(text).ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "US-4/S4")]
    public void ContainsInvisibleOrControlCharacters_RealLoneSurrogate_Found()
    {
        var text = new string(['a', (char)0xD800, '@', 'e', 'x', '.', 'c', 'o', 'm']);

        EmailNormalizer.ContainsInvisibleOrControlCharacters(text).ShouldBeTrue();
    }

    [Theory]
    [InlineData("anna.k@example.com")]
    [InlineData("jos\u00E9@example.com")]
    [InlineData("\u0430\u043D\u043D\u0430@\u043F\u0440\u0438\u043C\u0435\u0440.\u0440\u0444")]
    [InlineData("o'brien+tag@example.co.uk")]
    [Trait("AC", "US-4/S4")]
    public void ContainsInvisibleOrControlCharacters_VisibleAddresses_NotFound(string text)
    {
        EmailNormalizer.ContainsInvisibleOrControlCharacters(text).ShouldBeFalse();
    }
}
