using AIAnimalFind.Web.Auth;
using AIAnimalFind.Web.Main;
using Microsoft.Extensions.Time.Testing;

namespace AIAnimalFind.Web.UnitTests.Main;

/// <summary>FEAT-017 US-1: the chip rule of the form. The rows are the same as in the Main test (kept in sync by hand: Web does not reference Main).</summary>
public sealed class ChipInputTests
{
    [Theory]
    [Trait("AC", "FEAT-017/US-1/S1")]
    [InlineData("981020000123456", ChipInputCheck.Ok)]
    [InlineData("981 020 000 123 456", ChipInputCheck.Ok)]
    [InlineData("981-020-000-123-456", ChipInputCheck.Ok)]
    [InlineData("981 020-000 123 456", ChipInputCheck.Ok)]
    [InlineData("981\t020\t000123456", ChipInputCheck.Ok)]
    [InlineData("981\u00A0020\u00A0000123456", ChipInputCheck.Ok)]
    [InlineData("981\u2010020\u2011000\u2012123\u2013456", ChipInputCheck.Ok)]
    [InlineData("981\u2014020\u2015000123456", ChipInputCheck.Ok)]
    [InlineData("981\u2212020000123456", ChipInputCheck.Ok)]
    [InlineData("abcdef123456", ChipInputCheck.Ok)]
    [InlineData("ab-12 cd 3456", ChipInputCheck.Ok)]
    [InlineData("  981020000123456  ", ChipInputCheck.Ok)]
    [InlineData("-981020000123456-", ChipInputCheck.Ok)]
    [InlineData(" - - ", ChipInputCheck.Ok)]
    [InlineData("", ChipInputCheck.Ok)]
    [InlineData(null, ChipInputCheck.Ok)]
    [InlineData("123456789", ChipInputCheck.Ok)]
    [InlineData("12345678", ChipInputCheck.Ok)]
    [InlineData("12345678901234567890123", ChipInputCheck.Ok)]
    [InlineData("123456789012345678901234", ChipInputCheck.TooLong)]
    [InlineData("98102000012345!", ChipInputCheck.Characters)]
    [InlineData("981_020000123456", ChipInputCheck.Characters)]
    [InlineData("981.020000123456", ChipInputCheck.Characters)]
    [InlineData("98102000012345\u0410", ChipInputCheck.Characters)]
    [InlineData("98102000012345\uFF11", ChipInputCheck.Characters)]
    [InlineData("98102000012345\U0001F436", ChipInputCheck.Characters)]
    [InlineData("98102000012345\u00E9", ChipInputCheck.Characters)]
    public void Check_Spellings(string? raw, ChipInputCheck expected)
    {
        ChipInput.Check(raw).ShouldBe(expected);
    }

    // The same invisible format characters as in the Main test: removed, never an error (QA D-2).
    [Theory]
    [Trait("AC", "FEAT-017/US-1/S2")]
    [InlineData("98102000012345\u200B6", ChipInputCheck.Ok)]
    [InlineData("981\u200C02000012345\u200D6", ChipInputCheck.Ok)]
    [InlineData("\u2060981020000123456\u2060", ChipInputCheck.Ok)]
    [InlineData("\uFEFF981020000123456", ChipInputCheck.Ok)]
    [InlineData("98102000\u00AD0123456", ChipInputCheck.Ok)]
    [InlineData("\u200B\uFEFF", ChipInputCheck.Ok)]
    [InlineData("98102000012345\u212A", ChipInputCheck.Characters)]
    [InlineData("98102000012345\u017F", ChipInputCheck.Characters)]
    [InlineData("98102000012345\u0131", ChipInputCheck.Characters)]
    [InlineData("98102000012\n3456", ChipInputCheck.Characters)]
    [InlineData("98102000012\r\n3456", ChipInputCheck.Characters)]
    [InlineData("98102000012\03456", ChipInputCheck.Characters)]
    public void Check_InvisibleFormatCharactersAreDropped_LookAlikesAndControlCharactersStayRefused(string raw, ChipInputCheck expected)
    {
        ChipInput.Check(raw).ShouldBe(expected);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-1/S2")]
    public void Check_InvisibleCharactersCountInTheRawLength_ButNotInTheNormalisedLength()
    {
        ChipInput.Check("1" + new string('\u200B', 64)).ShouldBe(ChipInputCheck.TooLong);
        ChipInput.Check(new string('1', 23) + new string('\u200B', 30)).ShouldBe(ChipInputCheck.Ok);
        ChipInput.Check(new string('1', 24) + "\u200B").ShouldBe(ChipInputCheck.TooLong);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-1/S4")]
    public void Check_RawOver64_IsTooLong()
    {
        ChipInput.Check(string.Concat(Enumerable.Repeat("1 ", 33))).ShouldBe(ChipInputCheck.TooLong);
        ChipInput.Check(new string(' ', 64)).ShouldBe(ChipInputCheck.Ok);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-1/S4")]
    public void Limits_AreTheOnesOfMain()
    {
        // Main: ChipNumber.MaxLength 23 and MaxRawLength 64 (architecture 1, decision D4).
        ChipInput.MaxLength.ShouldBe(23);
        ChipInput.MaxRawLength.ShouldBe(64);
    }
}

public sealed class ListingInputValidatorChipTests
{
    private static ListingFormInput Valid(string? chip) => new()
    {
        Type = "Lost",
        Species = "Cat",
        OccurredOn = "2026-10-14",
        AreaText = "Vilnius, Antakalnis",
        Latitude = "54.7234",
        Longitude = "25.3321",
        RadiusMetres = "500",
        ChipNumber = chip,
    };

    private static ListingFormErrors Check(string? chip) =>
        new ListingInputValidator(new FakeTimeProvider(new DateTimeOffset(2026, 10, 14, 12, 0, 0, TimeSpan.Zero))).Validate(Valid(chip), []);

    [Fact]
    [Trait("AC", "FEAT-017/US-1/S2")]
    public void Validate_SpacesAndDashes_Pass()
    {
        Check("981 020-000 123 456").Any.ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-1/S2")]
    public void Validate_InvisibleFormatCharacters_Pass_ButALookAlikeLetterGivesTheCharactersText()
    {
        Check("981\u200B020\uFEFF000123456\u00AD").Any.ShouldBeFalse();
        Check("98102000012345\u212A").Fields["chipNumber"].ShouldBe([UiText.ChipCharacters]);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-1/S3")]
    public void Validate_Symbol_GivesTheCharactersText()
    {
        Check("98102000012345!").Fields["chipNumber"].ShouldBe([UiText.ChipCharacters]);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-1/S4")]
    public void Validate_TooLong_GivesTheLengthText()
    {
        Check(new string('9', 24)).Fields["chipNumber"].ShouldBe([UiText.ChipInvalid]);
    }
}
