using Main.Domain;
using Main.Domain.Listings;
using Main.UnitTests.TestSupport;

namespace Main.UnitTests.Domain;

/// <summary>FEAT-017 US-1: the chip normal form, the matching key, and what the aggregate does with them.</summary>
public sealed class ChipNumberTests
{
    // The same rows exist in the Web test assembly (ChipInputTests); keep them in sync by hand.
    [Theory]
    [Trait("AC", "FEAT-017/US-1/S1")]
    [InlineData("981020000123456", "981020000123456", ChipCheck.Ok)]
    [InlineData("981 020 000 123 456", "981020000123456", ChipCheck.Ok)]
    [InlineData("981-020-000-123-456", "981020000123456", ChipCheck.Ok)]
    [InlineData("981 020-000 123 456", "981020000123456", ChipCheck.Ok)]
    [InlineData("981\t020\t000123456", "981020000123456", ChipCheck.Ok)]
    [InlineData("981 020 000123456", "981020000123456", ChipCheck.Ok)]
    [InlineData("981‐020‑000‒123–456", "981020000123456", ChipCheck.Ok)]
    [InlineData("981—020―000123456", "981020000123456", ChipCheck.Ok)]
    [InlineData("981−020000123456", "981020000123456", ChipCheck.Ok)]
    [InlineData("abcdef123456", "ABCDEF123456", ChipCheck.Ok)]
    [InlineData("ab-12 cd 3456", "AB12CD3456", ChipCheck.Ok)]
    [InlineData("  981020000123456  ", "981020000123456", ChipCheck.Ok)]
    [InlineData("-981020000123456-", "981020000123456", ChipCheck.Ok)]
    [InlineData(" - - ", null, ChipCheck.Ok)]
    [InlineData("", null, ChipCheck.Ok)]
    [InlineData(null, null, ChipCheck.Ok)]
    [InlineData("123456789", "123456789", ChipCheck.Ok)]
    [InlineData("12345678", "12345678", ChipCheck.Ok)]
    [InlineData("12345678901234567890123", "12345678901234567890123", ChipCheck.Ok)]
    [InlineData("123456789012345678901234", null, ChipCheck.TooLong)]
    [InlineData("98102000012345!", null, ChipCheck.Characters)]
    [InlineData("981_020000123456", null, ChipCheck.Characters)]
    [InlineData("981.020000123456", null, ChipCheck.Characters)]
    [InlineData("98102000012345А", null, ChipCheck.Characters)]
    [InlineData("98102000012345１", null, ChipCheck.Characters)]
    [InlineData("98102000012345\U0001F436", null, ChipCheck.Characters)]
    [InlineData("98102000012345é", null, ChipCheck.Characters)]
    public void Normalize_Spellings_GiveTheStoredForm(string? input, string? expected, ChipCheck check)
    {
        ChipNumber.TryNormalize(input, out var normalized).ShouldBe(check);
        normalized.ShouldBe(expected);

        if (check == ChipCheck.Ok)
        {
            ChipNumber.Normalize(input).ShouldBe(expected);
        }
        else
        {
            var code = check == ChipCheck.Characters ? DomainErrorCodes.ChipNumberCharacters : DomainErrorCodes.ChipNumberInvalid;
            Should.Throw<DomainException>(() => ChipNumber.Normalize(input)).Code.ShouldBe(code);
        }
    }

    [Theory]
    [Trait("AC", "FEAT-017/US-1/S5")]
    [InlineData("12345678", null)]
    [InlineData("123456789", "123456789")]
    [InlineData(null, null)]
    public void MatchKeyOf_ShortChip_IsNull(string? chip, string? key)
    {
        ChipNumber.MatchKeyOf(chip, 9).ShouldBe(key);
    }

    [Fact]
    [Trait("AC", "FEAT-017/BR-1")]
    public void MatchKeyOf_UsesTheGivenMinimum()
    {
        ChipNumber.MatchKeyOf("1234567890", 12).ShouldBeNull();
        ChipNumber.MatchKeyOf("1234567890", 10).ShouldBe("1234567890");
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-1/S4")]
    public void Normalize_RawOver64_IsTooLong()
    {
        var raw = string.Concat(Enumerable.Repeat("1 ", 33));

        ChipNumber.TryNormalize(raw, out var normalized).ShouldBe(ChipCheck.TooLong);
        normalized.ShouldBeNull();
        ChipNumber.TryNormalize(new string(' ', 64), out _).ShouldBe(ChipCheck.Ok);
    }
}

/// <summary>What the aggregate does with the chip (create, edit, delete, close, remove).</summary>
public sealed class ListingChipTests
{
    private static readonly DateTimeOffset _later = ListingBuilder.Now.AddHours(5);

    private static ListingEdit EditWith(Listing listing, string? chip) => new(
        listing.OccurredOn,
        listing.AreaText,
        listing.Location,
        listing.RadiusMetres,
        listing.Description,
        listing.Breed,
        listing.Colour,
        listing.Size,
        chip,
        listing.Collar,
        listing.SightingOnly,
        [],
        [],
        listing.WhereNow,
        listing.WhereNowName);

    [Fact]
    [Trait("AC", "FEAT-017/US-1/S1")]
    public void Create_WithChip_SetsChipMatchSince()
    {
        var listing = Listing.Create(ListingBuilder.New(chip: "981 020-000 123 456"), ListingBuilder.Now);

        listing.ChipNumber.ShouldBe("981020000123456");
        listing.ChipMatchSince.ShouldBe(ListingBuilder.Now);
        listing.ChipKey().ShouldBe("981020000123456");
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-2/S6")]
    public void Create_WithoutChip_LeavesItNull()
    {
        var listing = Listing.Create(ListingBuilder.New(), ListingBuilder.Now);

        listing.ChipMatchSince.ShouldBeNull();
        listing.ChipKey().ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-3/S1")]
    public void Edit_ChipChanged_MovesChipMatchSince()
    {
        var listing = Listing.Create(ListingBuilder.New(chip: "981020000123456"), ListingBuilder.Now);

        listing.Edit(EditWith(listing, "981020000999999"), _later);

        listing.ChipMatchSince.ShouldBe(_later);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-3/S2")]
    public void Edit_SameChipAfterNormalising_KeepsChipMatchSince()
    {
        var listing = Listing.Create(ListingBuilder.New(chip: "981020000123456"), ListingBuilder.Now);

        listing.Edit(EditWith(listing, "981 020 000 123 456"), _later);

        listing.ChipMatchSince.ShouldBe(ListingBuilder.Now);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-3/S4")]
    public void Edit_ChipCleared_ClearsChipMatchSince()
    {
        var listing = Listing.Create(ListingBuilder.New(chip: "981020000123456"), ListingBuilder.Now);

        listing.Edit(EditWith(listing, null), _later);

        listing.ChipNumber.ShouldBeNull();
        listing.ChipMatchSince.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-11/S3")]
    public void Delete_ErasesChipAndSince()
    {
        var listing = Listing.Create(ListingBuilder.New(chip: "981020000123456"), ListingBuilder.Now);

        listing.Delete(_later);

        listing.ChipNumber.ShouldBeNull();
        listing.ChipMatchSince.ShouldBeNull();
        listing.IsDeleted.ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-6/S4")]
    public void Close_And_Remove_KeepTheChip()
    {
        var closed = Listing.Create(ListingBuilder.New(chip: "981020000123456"), ListingBuilder.Now);
        closed.Close(CloseReason.Reunited, _later);
        var removed = Listing.Create(ListingBuilder.New(chip: "981020000123456"), ListingBuilder.Now);
        removed.Remove("spam", _later);

        closed.ChipNumber.ShouldBe("981020000123456");
        removed.ChipNumber.ShouldBe("981020000123456");
        removed.ChipMatchSince.ShouldBe(ListingBuilder.Now);
    }
}
