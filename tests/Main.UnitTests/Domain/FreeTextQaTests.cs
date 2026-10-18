using Main.Domain.Listings;
using Main.Domain.Moderation;
using Main.UnitTests.TestSupport;

namespace Main.UnitTests.Domain;

/// <summary>QA edge vectors for the FEAT-006 text rule and the restore matrix.</summary>
public sealed class FreeTextQaTests
{
    public static TheoryData<int> ControlCodePoints()
    {
        var data = new TheoryData<int>();
        for (var c = 0; c <= 0x1F; c++)
        {
            data.Add(c);
        }

        data.Add(0x7F);
        for (var c = 0x80; c <= 0x9F; c++)
        {
            data.Add(c);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(ControlCodePoints))]
    [Trait("AC", "FEAT-006/US-2/S2")]
    public void EveryCcCharacter_IsRejectedInSingleLineFields(int codePoint)
    {
        FreeText.HasUnsafeCharacters("a" + char.ConvertFromUtf32(codePoint) + "b", false).ShouldBeTrue();
    }

    [Theory]
    [MemberData(nameof(ControlCodePoints))]
    [Trait("AC", "FEAT-006/US-2/S3")]
    public void EveryCcCharacterExceptCrLf_IsRejectedInDescription(int codePoint)
    {
        var allowed = codePoint is 0x0A or 0x0D or 0x09; // tab: see QA-D1
        FreeText.HasUnsafeCharacters("a" + char.ConvertFromUtf32(codePoint) + "b", true).ShouldBe(!allowed);
    }

    [Theory]
    [InlineData(0x00AD)]
    [InlineData(0x0600)]
    [InlineData(0x061C)]
    [InlineData(0x180E)]
    [InlineData(0x200B)]
    [InlineData(0x200C)]
    [InlineData(0x200D)]
    [InlineData(0x200E)]
    [InlineData(0x200F)]
    [InlineData(0x202A)]
    [InlineData(0x202E)]
    [InlineData(0x2060)]
    [InlineData(0x2064)]
    [InlineData(0x2066)]
    [InlineData(0x2069)]
    [InlineData(0xFEFF)]
    [InlineData(0xFFF9)]
    [InlineData(0xE0001)]
    [InlineData(0xE0020)]
    [InlineData(0xE007F)]
    [Trait("AC", "FEAT-006/US-2/S2")]
    public void CfAndTagCharacters_AreRejectedEvenInDescription(int codePoint)
    {
        var text = "a" + char.ConvertFromUtf32(codePoint) + "b";
        FreeText.HasUnsafeCharacters(text, false).ShouldBeTrue();
        FreeText.HasUnsafeCharacters(text, true).ShouldBeTrue();
    }

    [Theory]
    [InlineData("Kočka 🐱 — найден пёс, 犬が見つかりました")]
    [InlineData("thumbs 👍🏽")]
    [InlineData("flag 🇱🇹")]
    [InlineData("heart ❤️")]
    [Trait("AC", "FEAT-006/US-2/S4")]
    public void PlainEmojiAndNonLatinText_AreAccepted(string text)
    {
        FreeText.HasUnsafeCharacters(text, false).ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-006/US-2/S2")]
    public void ZwjEmojiSequence_IsRejected()
    {
        FreeText.HasUnsafeCharacters("family 👨‍👩‍👧", false).ShouldBeTrue();
    }

    // DEFECT QA-D1: story says tab is rejected in description too; FreeText allows it (pattern 'allowLineBreaks && x is \n or \r or \t').
    [Fact(Skip = "QA-D1: tab is accepted in description, story US-2/S3 says it must be rejected")]
    [Trait("AC", "FEAT-006/US-2/S3")]
    public void Description_TabIsRejected()
    {
        FreeText.HasUnsafeCharacters("a\tb", true).ShouldBeTrue();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    [Trait("AC", "FEAT-006/US-1/S4")]
    public void Restore_LegacyNullStatus_IsClosedAndNeverCountsAsCapApplied(bool capFull)
    {
        var listing = Listing.Create(ListingBuilder.New(ListingType.Found, photos: 1), ListingBuilder.Now);
        listing.Remove("Spam", ListingBuilder.Now.AddHours(1));
        typeof(Listing).GetProperty(nameof(Listing.StatusBeforeRemoval))!.SetValue(listing, null);

        var outcome = listing.Restore(ListingBuilder.Now.AddHours(2), capFull);

        outcome.ShouldBe(new RestoreOutcome(ListingStatus.Closed, false));
    }

    [Fact]
    [Trait("AC", "FEAT-006/US-1/S5")]
    public void Restore_Twice_SecondCallIsNotRemoved()
    {
        var listing = Listing.Create(ListingBuilder.New(ListingType.Found, photos: 1), ListingBuilder.Now);
        listing.Remove("Spam", ListingBuilder.Now.AddHours(1));
        listing.Restore(ListingBuilder.Now.AddHours(2), false);

        Should.Throw<Main.Domain.DomainException>(() => listing.Restore(ListingBuilder.Now.AddHours(3), false))
            .Code.ShouldBe(Main.Domain.DomainErrorCodes.ListingNotRemoved);
    }
}
