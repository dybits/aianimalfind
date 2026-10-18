using Main.Domain;
using Main.Domain.Listings;
using Main.Domain.Moderation;
using Main.UnitTests.TestSupport;

namespace Main.UnitTests.Domain;

/// <summary>Control and format characters in report comments and moderator reasons are refused (SEC-F5D-01).</summary>
public sealed class FreeTextTests
{
    [Theory]
    [InlineData("plain text with spaces", false)]
    [InlineData("two\nlines\r\n\ttabbed", false)]
    [InlineData("bell\a", true)]
    [InlineData("nul\0", true)]
    [InlineData("rtl ‮ override", true)]
    [InlineData("isolate ⁦ here", true)]
    [InlineData("zero​width", true)]
    public void Comment_UnsafeCharactersAreRefused_LineBreaksAreKept(string comment, bool refused)
    {
        Action create = () => ListingReport.Create(Guid.NewGuid(), ListingBuilder.ListingId, Guid.NewGuid(), ReportReason.Other, comment, ListingBuilder.Now);

        if (refused)
        {
            var exception = Should.Throw<DomainException>(create);
            exception.Field.ShouldBe("comment");
            exception.Code.ShouldBe(DomainErrorCodes.CommentInvalid);
        }
        else
        {
            Should.NotThrow(create);
        }
    }

    [Theory]
    [InlineData("Offensive content", false)]
    [InlineData("two\nlines", true)]
    [InlineData("tab\there", true)]
    [InlineData("rtl ‮ override", true)]
    [InlineData("zero​width", true)]
    public void Reason_UnsafeCharactersAndLineBreaksAreRefused(string reason, bool refused)
    {
        if (refused)
        {
            var exception = Should.Throw<DomainException>(() => ModerationReason.Normalize(reason));
            exception.Code.ShouldBe(DomainErrorCodes.ReasonInvalid);
        }
        else
        {
            ModerationReason.Normalize(reason).ShouldBe(reason);
        }
    }

    [Theory]
    [Trait("AC", "FEAT-006/US-2/S1")]
    [InlineData("Kočka - \U0001F431", false, false)]
    [InlineData("rtl ‮ override", false, true)]
    [InlineData("zero​width", false, true)]
    [InlineData("bell\u0007", false, true)]
    [InlineData("tab\there", false, true)]
    [InlineData("tab\there", true, false)]
    [InlineData("next\u0085line", true, true)]
    [InlineData("tag \U000E0041", false, true)]
    [InlineData("tag \U000E0041", true, true)]
    [InlineData("zwj \U0001F408‍⬛", true, true)]
    [InlineData("line\r\nbreak", false, true)]
    [InlineData("line\r\nbreak", true, false)]
    public void HasUnsafeCharacters_ScansCodePoints(string text, bool allowLineBreaks, bool unsafeText)
    {
        FreeText.HasUnsafeCharacters(text, allowLineBreaks).ShouldBe(unsafeText);
    }

    [Fact]
    [Trait("AC", "FEAT-006/US-2/S1")]
    public void HasUnsafeCharacters_LoneSurrogates_AreUnsafeButPairsAreNot()
    {
        FreeText.HasUnsafeCharacters("lone " + '\uD800' + " high", false).ShouldBeTrue();
        FreeText.HasUnsafeCharacters("lone " + '\uDC00' + " low", true).ShouldBeTrue();
        FreeText.HasUnsafeCharacters("end" + '\uD83D', false).ShouldBeTrue();
        FreeText.HasUnsafeCharacters("pair 🐱", false).ShouldBeFalse();
    }

    [Fact]
    public void HasUnsafeCharacters_NullText_Throws()
    {
        Should.Throw<ArgumentNullException>(() => FreeText.HasUnsafeCharacters(null!, false));
    }
}
