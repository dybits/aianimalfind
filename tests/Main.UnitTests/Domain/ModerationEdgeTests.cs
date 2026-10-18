using System.Security.Claims;
using Main.Api.Hosting.Authorization;
using Main.Domain;
using Main.Domain.Listings;
using Main.Domain.Moderation;
using Main.UnitTests.TestSupport;

namespace Main.UnitTests.Domain;

/// <summary>QA edge cases for PR 4: staff claim matching, reason boundaries with unicode, the state machine cycle (US-6, US-7).</summary>
public sealed class ModerationEdgeTests
{
    private static readonly DateTimeOffset _later = ListingBuilder.Now.AddHours(3);

    private static Listing ActiveListing() => Listing.Create(ListingBuilder.New(ListingType.Found, photos: 1), ListingBuilder.Now);

    private static ClaimsPrincipal Principal(string type, params string[] roles) =>
        new(new ClaimsIdentity(roles.Select(r => new Claim(type, r)), "test"));

    [Theory]
    [Trait("AC", "FEAT-005/US-7/S9")]
    [InlineData("moderator")]
    [InlineData("ADMIN")]
    [InlineData("Moderator ")]
    [InlineData("ModeratorX")]
    [InlineData("Administrator")]
    [InlineData("")]
    public void TokenSaysStaff_OnlyTheExactRoleNames_AreStaff(string role)
    {
        StaffRoles.TokenSaysStaff(Principal("role", role)).ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-7/S7")]
    public void TokenSaysStaff_AModeratorNamedInAnotherClaimType_IsNotStaff()
    {
        StaffRoles.TokenSaysStaff(Principal("roles", "Moderator")).ShouldBeFalse();
        StaffRoles.TokenSaysStaff(Principal("name", "Admin")).ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-7/S1")]
    public void Reason_OfExactly500UnicodeCharacters_IsAccepted_AndTheTrimmedEmojiReasonIsKept()
    {
        var listing = ActiveListing();
        var text = new string('ž', 500);

        listing.Remove("\t" + text + "\n", _later);

        listing.RemovalReason.ShouldBe(text);
        ModerationReason.Normalize(" 🐕 sprendimas ").ShouldBe("🐕 sprendimas");
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-7/S4")]
    [InlineData(" ")]
    [InlineData("\r\n\t ")]
    public void Reason_OfOnlyWhitespace_IsRequiredError_AndNothingChanges(string reason)
    {
        var listing = ActiveListing();

        var ex = Should.Throw<DomainException>(() => listing.Remove(reason, _later));

        ex.Code.ShouldBe(DomainErrorCodes.ReasonRequired);
        listing.Status.ShouldBe(ListingStatus.Active);
        listing.RemovalReason.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-7/S2")]
    public void RemoveRestoreRemove_Cycle_EndsRemovedWithTheLatestReasonOnly()
    {
        var listing = ActiveListing();

        listing.Remove("First", _later);
        listing.Restore(_later.AddHours(1), false);
        listing.Status.ShouldBe(ListingStatus.Active);
        listing.RemovalReason.ShouldBeNull();
        listing.Remove("Second", _later.AddHours(2));

        listing.Status.ShouldBe(ListingStatus.Removed);
        listing.RemovalReason.ShouldBe("Second");
        listing.RemovedAt.ShouldBe(_later.AddHours(2));
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-7/S2")]
    public void Restore_ADeletedRemovedListing_IsNotRestorable()
    {
        var listing = ActiveListing();
        listing.Remove("Spam", _later);
        listing.Delete(_later.AddHours(1));

        var ex = Should.Throw<DomainException>(() => listing.Restore(_later.AddHours(2), false));

        ex.Code.ShouldBe(DomainErrorCodes.ListingNotRemoved);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-7/S3")]
    public void Touch_WithAnEarlierOrEqualClock_StillMovesUpdatedAtForward()
    {
        var listing = ActiveListing();
        var before = listing.UpdatedAt;

        listing.Touch(before);
        var afterEqual = listing.UpdatedAt;
        listing.Touch(before.AddDays(-1));

        afterEqual.ShouldBeGreaterThan(before);
        listing.UpdatedAt.ShouldBeGreaterThan(afterEqual);
        listing.Status.ShouldBe(ListingStatus.Active);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-6/S2")]
    public void Report_CommentOf500Emoji_CountsUtf16Units_AndIsRejectedAtTheDocumentedLength()
    {
        // Length is counted in UTF-16 units (string.Length): an emoji counts 2. Documented so the Web counter matches.
        var ok = new string('x', 500);
        var tooLong = ok + "🐕";

        Should.NotThrow(() => ReportComment(ok));
        Should.Throw<DomainException>(() => ReportComment(tooLong)).Code.ShouldBe(DomainErrorCodes.CommentTooLong);
    }

    private static ListingReport ReportComment(string comment) =>
        ListingReport.Create(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), ReportReason.Other, comment, ListingBuilder.Now);
}
