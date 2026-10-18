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
}
