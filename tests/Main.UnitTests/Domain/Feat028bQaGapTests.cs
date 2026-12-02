using Main.Domain.Listings;
using Main.UnitTests.TestSupport;

namespace Main.UnitTests.Domain;

/// <summary>QA additions for FEAT-028 PR-B: the story scenarios of US-2 and US-3 with the exact dates of the Gherkin text.</summary>
public sealed class Feat028bQaGapTests
{
    private static DateTimeOffset Utc(int y, int m, int d) => new(y, m, d, 0, 0, 0, TimeSpan.Zero);

    private static Listing Closed(DateTimeOffset at)
    {
        var listing = ListingBuilder.Created();
        listing.Close(CloseReason.Reunited, at);
        return listing;
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-2/S1")]
    public void ClosedOn20270110_IsDueOn20270710_NotDeletableOneSecondBefore_DeletableAtTheDate_WhenWarned()
    {
        var listing = Closed(Utc(2027, 1, 10));
        listing.MarkRetentionNotice(Utc(2027, 7, 1));

        listing.RetentionDueAt.ShouldBe(Utc(2027, 7, 10));
        ListingRetention.IsDeletable(listing, Utc(2027, 7, 10).AddSeconds(-1), authorMailable: true).ShouldBeFalse();
        ListingRetention.IsDeletable(listing, Utc(2027, 7, 10), authorMailable: true).ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-2/S2")]
    public void ReopenedOn20270601AndClosedAgainOn20270620_IsDueOn20271220_AndTheFirstClockNeverFires()
    {
        var listing = Closed(Utc(2027, 1, 10));
        listing.Reopen(Utc(2027, 6, 1));
        ListingRetention.IsDeletable(listing, Utc(2027, 7, 11), authorMailable: false).ShouldBeFalse("reopened: not Closed and no date");

        listing.Close(CloseReason.Other, Utc(2027, 6, 20));

        listing.RetentionDueAt.ShouldBe(Utc(2027, 12, 20));
        ListingRetention.IsDeletable(listing, Utc(2027, 7, 11), authorMailable: false).ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-2/S3")]
    public void ReopenAfterTheWarning_CancelsTheDeletion_AndNoSecondWarningIsDueForThatClosing()
    {
        var listing = Closed(Utc(2027, 1, 10));
        listing.MarkRetentionNotice(Utc(2027, 7, 3));

        listing.Reopen(Utc(2027, 7, 5));

        ListingRetention.IsDeletable(listing, Utc(2027, 7, 20), authorMailable: true).ShouldBeFalse();
        ListingRetention.IsInWarningWindow(listing, Utc(2027, 7, 20)).ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-3/S4")]
    public void MailSentLateAfterTheDueDate_MovesTheDeletionToSevenDaysAfterTheMail()
    {
        var listing = Closed(Utc(2027, 1, 10));
        var sent = Utc(2027, 7, 15);

        listing.MarkRetentionNotice(sent);

        listing.RetentionDueAt.ShouldBe(sent.AddDays(7));
        ListingRetention.IsDeletable(listing, sent.AddDays(7).AddSeconds(-1), authorMailable: true).ShouldBeFalse();
        ListingRetention.IsDeletable(listing, sent.AddDays(7), authorMailable: true).ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-3/S3")]
    public void UnverifiedAuthor_NeverInTheWarningQueue_ButDeletableOnTheDueDateOnly()
    {
        var listing = Closed(Utc(2027, 1, 10));

        ListingRetention.IsDeletable(listing, Utc(2027, 7, 9), authorMailable: false).ShouldBeFalse();
        ListingRetention.IsDeletable(listing, Utc(2027, 7, 10), authorMailable: false).ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-2/S4")]
    public void RemovedListing_IsNeverDeletable_EvenPastTheDate_AndAnActiveListingNeverHasAClock()
    {
        var listing = Closed(Utc(2027, 1, 10));
        listing.MarkRetentionNotice(Utc(2027, 7, 1));
        listing.Remove("test", Utc(2027, 6, 10));

        ListingRetention.IsDeletable(listing, Utc(2028, 1, 1), authorMailable: true).ShouldBeFalse();
        ListingRetention.IsInWarningWindow(ListingBuilder.Created(), Utc(2030, 1, 1)).ShouldBeFalse();
    }
}
