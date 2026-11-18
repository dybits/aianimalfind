using Main.Domain.Listings;

namespace Main.UnitTests.Domain;

/// <summary>FEAT-017 QA: look-alike and invisible characters, the raw-length boundary, and that every spelling of one chip gives one matching key.</summary>
public sealed class ChipNormalisationQaTests
{
    // Characters that upper-case or fold to an ASCII letter in some cultures, or that are invisible when pasted from a PDF or a chat.
    [Theory]
    [Trait("AC", "FEAT-017/US-1/S2")]
    [InlineData("98102000012345\u212A")] // Kelvin sign, looks like K
    [InlineData("98102000012345\u017F")] // long s, upper-cases to S
    [InlineData("98102000012345\u0131")] // dotless i, upper-cases to I in Turkish culture
    [InlineData("98102000012\n3456")]    // line break
    [InlineData("98102000012\r\n3456")]
    [InlineData("98102000012\03456")]    // NUL
    [InlineData("981020000123456;DROP TABLE Listings")]
    [InlineData("981020000123456<script>")]
    public void Normalize_LookAlikeInvisibleAndInjectionCharacters_AreRejectedAsCharacters(string input)
    {
        ChipNumber.TryNormalize(input, out var normalized).ShouldBe(ChipCheck.Characters);
        normalized.ShouldBeNull();
    }

    // Invisible format characters (Unicode category Cf) are removed silently: the same key as the clean chip.
    [Theory]
    [Trait("AC", "FEAT-017/US-1/S2")]
    [InlineData("98102000012345\u200B6")] // zero width space
    [InlineData("981\u200C02000012345\u200D6")] // ZWNJ and ZWJ
    [InlineData("\u2060981020000123456\u2060")] // word joiner
    [InlineData("\uFEFF981020000123456")] // byte order mark
    [InlineData("98102000\u00AD0123456")] // soft hyphen
    [InlineData("\u200B981 020\u200B-000 123 456\uFEFF")]
    public void Normalize_InvisibleFormatCharacters_AreRemovedAndGiveTheSameKey(string input)
    {
        ChipNumber.TryNormalize(input, out var normalized).ShouldBe(ChipCheck.Ok);
        normalized.ShouldBe("981020000123456");
        ChipNumber.Normalize(input).ShouldBe("981020000123456");
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-1/S2")]
    public void Normalize_OnlyInvisibleCharacters_MeansNoChip_AndTheyCountInTheRawLength()
    {
        ChipNumber.TryNormalize("\u200B\uFEFF\u2060", out var normalized).ShouldBe(ChipCheck.Ok);
        normalized.ShouldBeNull();
        ChipNumber.TryNormalize("1" + new string('\u200B', 64), out _).ShouldBe(ChipCheck.TooLong);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-1/S1")]
    public void Normalize_NonBreakingSpace_IsASeparator()
    {
        ChipNumber.TryNormalize("981\u00A0020\u00A0000123456", out var normalized).ShouldBe(ChipCheck.Ok);
        normalized.ShouldBe("981020000123456");
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-1/S3")]
    public void Normalize_RawLengthBoundary_64Passes_65IsTooLong()
    {
        // 23 characters plus 41 separators = 64 raw characters, still fine; one more raw character is refused before any scan.
        var at64 = "12345678901234567890123" + new string('-', 41);
        at64.Length.ShouldBe(64);
        ChipNumber.TryNormalize(at64, out var normalized).ShouldBe(ChipCheck.Ok);
        normalized.ShouldBe("12345678901234567890123");

        ChipNumber.TryNormalize(at64 + "-", out _).ShouldBe(ChipCheck.TooLong);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-3/S2")]
    public void Normalize_LengthBoundaries_8Short_9Key_23Last_24TooLong()
    {
        ChipNumber.MatchKeyOf(ChipNumber.Normalize(new string('A', 8)), 9).ShouldBeNull();
        ChipNumber.MatchKeyOf(ChipNumber.Normalize(new string('A', 9)), 9).ShouldBe(new string('A', 9));
        ChipNumber.MatchKeyOf(ChipNumber.Normalize(new string('A', 23)), 9).ShouldBe(new string('A', 23));
        ChipNumber.TryNormalize(new string('A', 24), out _).ShouldBe(ChipCheck.TooLong);
        // 8 characters hidden among separators is still short (the length is counted after normalising).
        ChipNumber.MatchKeyOf(ChipNumber.Normalize("1234 - 5678"), 9).ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-1/S1")]
    public void Normalize_EverySpellingOfOneChip_GivesOneMatchingKey()
    {
        string[] spellings =
        [
            "981020000123456", "981 020 000 123 456", "981-020-000-123-456", "981 020-000 123 456", " 981020000123456 ",
            "981\u2010020\u2011000\u2012123\u2013456", "981\u2014020\u2015000123456", "981\u2212020000123456",
            "981\u00A0020\u00A0000123456", "981\t020\t000123456", "-981-020-000-123-456-",
        ];

        spellings.Select(s => ChipNumber.MatchKeyOf(ChipNumber.Normalize(s))).Distinct().ShouldBe(["981020000123456"]);

        string[] letters = ["ab12cd3456", "AB12CD3456", "Ab-12 Cd-3456", "aB 12 cD 3456"];
        letters.Select(s => ChipNumber.MatchKeyOf(ChipNumber.Normalize(s))).Distinct().ShouldBe(["AB12CD3456"]);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-1/S2")]
    public void Normalize_IsIndependentOfTheCurrentCulture()
    {
        var previous = Thread.CurrentThread.CurrentCulture;
        try
        {
            Thread.CurrentThread.CurrentCulture = new System.Globalization.CultureInfo("tr-TR");
            ChipNumber.Normalize("abcdefghi").ShouldBe("ABCDEFGHI");
        }
        finally
        {
            Thread.CurrentThread.CurrentCulture = previous;
        }
    }
}
