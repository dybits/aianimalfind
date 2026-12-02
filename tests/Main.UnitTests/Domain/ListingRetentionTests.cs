using Main.Domain.Listings;
using Main.Domain.Moderation;
using Main.UnitTests.TestSupport;

namespace Main.UnitTests.Domain;

/// <summary>The retention clock of a closed listing and the report scrub of a purge (FEAT-028, US-2, US-3, BR-5, BR-6).</summary>
public sealed class ListingRetentionTests
{
    private static readonly DateTimeOffset _closedAt = new(2026, 12, 2, 9, 30, 0, TimeSpan.Zero);

    private static Listing ClosedListing(DateTimeOffset? at = null)
    {
        var listing = ListingBuilder.Created();
        listing.Close(CloseReason.Reunited, at ?? _closedAt);
        return listing;
    }

    [Theory]
    [InlineData("2026-12-02T09:30:00+00:00", "2027-06-02T09:30:00+00:00")]
    [InlineData("2026-08-31T10:00:00+00:00", "2027-02-28T10:00:00+00:00")]
    [InlineData("2027-08-31T10:00:00+00:00", "2028-02-29T10:00:00+00:00")]
    [InlineData("2026-12-31T23:59:59+00:00", "2027-06-30T23:59:59+00:00")]
    [Trait("AC", "FEAT-028/US-2/S1")]
    public void DueDateFor_IsSixCalendarMonthsLater_AndClampsTheMonthEnd(string closed, string expected)
    {
        ListingRetention.DueDateFor(DateTimeOffset.Parse(closed, System.Globalization.CultureInfo.InvariantCulture)).ShouldBe(DateTimeOffset.Parse(expected, System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    public void DueDateFor_CountsOnTheUtcInstant_NotTheLocalOffset()
    {
        var local = new DateTimeOffset(2026, 8, 31, 1, 0, 0, TimeSpan.FromHours(3));

        ListingRetention.DueDateFor(local).ShouldBe(new DateTimeOffset(2027, 2, 28, 22, 0, 0, TimeSpan.Zero));
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-2/S1")]
    public void Close_SetsTheDueDate_AndNoNotice()
    {
        var listing = ClosedListing();

        listing.RetentionDueAt.ShouldBe(new DateTimeOffset(2027, 6, 2, 9, 30, 0, TimeSpan.Zero));
        listing.RetentionNoticeAt.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-2/S2")]
    public void Reopen_ClearsDueDateAndNotice_AndAReCloseStartsANewClock()
    {
        var listing = ClosedListing();
        listing.MarkRetentionNotice(_closedAt.AddMonths(6));

        listing.Reopen(_closedAt.AddMonths(6).AddDays(1));

        listing.RetentionDueAt.ShouldBeNull();
        listing.RetentionNoticeAt.ShouldBeNull();

        var again = _closedAt.AddMonths(7);
        listing.Close(CloseReason.Other, again);
        listing.RetentionDueAt.ShouldBe(again.AddMonths(6));
        listing.RetentionNoticeAt.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-2/S4")]
    public void Remove_LeavesTheDates_SoTheClockIsOnlySuspendedByTheStatus()
    {
        var listing = ClosedListing();
        var due = listing.RetentionDueAt;

        listing.Remove("Spam", _closedAt.AddDays(10));

        listing.RetentionDueAt.ShouldBe(due);
        ListingRetention.IsDeletable(listing, due!.Value.AddYears(1), authorMailable: false).ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-2/S4")]
    public void Restore_ToClosed_KeepsTheOriginalDate_WhenItIsFarAway()
    {
        var listing = ClosedListing();
        var due = listing.RetentionDueAt;
        listing.Remove("Spam", _closedAt.AddDays(10));

        listing.Restore(_closedAt.AddDays(20), activeLimitReached: false);

        listing.Status.ShouldBe(ListingStatus.Closed);
        listing.RetentionDueAt.ShouldBe(due);
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-2/S4")]
    public void Restore_ToClosed_NeverEndsLessThanSevenDaysAfterTheRestore()
    {
        var listing = ClosedListing();
        var restore = listing.RetentionDueAt!.Value.AddDays(-2);
        listing.Remove("Spam", restore.AddDays(-1));

        listing.Restore(restore, activeLimitReached: false);

        listing.RetentionDueAt.ShouldBe(restore.AddDays(7));
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-2/S4")]
    public void Restore_ToActive_ClearsBothDates()
    {
        var listing = ListingBuilder.Created();
        listing.Remove("Spam", _closedAt);

        listing.Restore(_closedAt.AddDays(1), activeLimitReached: false);

        listing.Status.ShouldBe(ListingStatus.Active);
        listing.RetentionDueAt.ShouldBeNull();
    }

    [Fact]
    public void Restore_ActiveListingHeldBackByTheCap_BecomesClosedWithAFreshSixMonths()
    {
        var listing = ListingBuilder.Created();
        listing.Remove("Spam", _closedAt);
        var restore = _closedAt.AddDays(3);

        listing.Restore(restore, activeLimitReached: true);

        listing.Status.ShouldBe(ListingStatus.Closed);
        listing.RetentionDueAt.ShouldBe(restore.AddMonths(6));
    }

    [Fact]
    public void Restore_LegacyClosedListingWithoutADate_StartsFromTheOriginalCloseDateWithTheFloor()
    {
        // A row closed 9 months ago that never got a date: the original date is in the past, so the floor decides.
        var listing = ClosedListing(_closedAt.AddMonths(-9));
        typeof(Listing).GetProperty(nameof(Listing.RetentionDueAt))!.SetValue(listing, null);
        listing.Remove("Spam", _closedAt.AddDays(-1));

        listing.Restore(_closedAt, activeLimitReached: false);

        listing.RetentionDueAt.ShouldBe(_closedAt.AddDays(7));
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-3/S1")]
    public void MarkRetentionNotice_MovesTheDate_ToAtLeastSevenDaysAfterTheMail()
    {
        var listing = ClosedListing();
        var sent = listing.RetentionDueAt!.Value.AddDays(-2);

        listing.MarkRetentionNotice(sent);

        listing.RetentionNoticeAt.ShouldBe(sent);
        listing.RetentionDueAt.ShouldBe(sent.AddDays(7));
    }

    [Fact]
    public void MarkRetentionNotice_KeepsALaterDate_AndIsIgnoredTheSecondTime()
    {
        var listing = ClosedListing();
        var due = listing.RetentionDueAt!.Value;
        var sent = due.AddDays(-10);

        listing.MarkRetentionNotice(sent);
        listing.MarkRetentionNotice(sent.AddDays(1));

        listing.RetentionDueAt.ShouldBe(due);
        listing.RetentionNoticeAt.ShouldBe(sent);
    }

    [Fact]
    public void MarkRetentionNotice_OnAnActiveOrDeletedOrRemovedListing_DoesNothing()
    {
        var active = ListingBuilder.Created();
        active.MarkRetentionNotice(_closedAt);
        active.RetentionNoticeAt.ShouldBeNull();

        var deleted = ClosedListing();
        deleted.Delete(_closedAt.AddDays(1));
        deleted.MarkRetentionNotice(_closedAt.AddDays(2));
        deleted.RetentionNoticeAt.ShouldBeNull();

        var removed = ClosedListing();
        removed.Remove("Spam", _closedAt.AddDays(1));
        removed.MarkRetentionNoticeFailed(_closedAt.AddDays(2));
        removed.RetentionNoticeAt.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-3/S4")]
    public void MarkRetentionNoticeFailed_NeverAllowsADeletionEarlierThanSevenDaysAfterTheRejection()
    {
        var listing = ClosedListing();
        var failed = listing.RetentionDueAt!.Value.AddDays(-1);

        listing.MarkRetentionNoticeFailed(failed);

        listing.RetentionNoticeAt.ShouldBe(failed);
        listing.RetentionDueAt.ShouldBe(failed.AddDays(7));
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-2/S1")]
    public void IsDeletable_RequiresTheDate_AndTheNoticeOrAnUnmailableAuthor()
    {
        var listing = ClosedListing();
        var due = listing.RetentionDueAt!.Value;

        ListingRetention.IsDeletable(listing, due.AddTicks(-1), authorMailable: false).ShouldBeFalse();
        ListingRetention.IsDeletable(listing, due, authorMailable: false).ShouldBeTrue();
        ListingRetention.IsDeletable(listing, due.AddDays(1), authorMailable: true).ShouldBeFalse();

        listing.MarkRetentionNotice(due.AddDays(-8));
        ListingRetention.IsDeletable(listing, due, authorMailable: true).ShouldBeTrue();
    }

    [Fact]
    public void IsDeletable_NeverForActiveRemovedOrDeletedListings()
    {
        var active = ListingBuilder.Created();
        ListingRetention.IsDeletable(active, DateTimeOffset.MaxValue, authorMailable: false).ShouldBeFalse();

        var removed = ClosedListing();
        removed.Remove("Spam", _closedAt.AddDays(1));
        ListingRetention.IsDeletable(removed, DateTimeOffset.MaxValue, authorMailable: false).ShouldBeFalse();

        var deleted = ClosedListing();
        deleted.Delete(_closedAt.AddDays(1));
        ListingRetention.IsDeletable(deleted, DateTimeOffset.MaxValue, authorMailable: false).ShouldBeFalse();
    }

    [Fact]
    public void IsInWarningWindow_StartsSevenDaysBeforeTheDate_AndEndsWithTheNotice()
    {
        var listing = ClosedListing();
        var due = listing.RetentionDueAt!.Value;

        ListingRetention.IsInWarningWindow(listing, due.AddDays(-7).AddTicks(-1)).ShouldBeFalse();
        ListingRetention.IsInWarningWindow(listing, due.AddDays(-7)).ShouldBeTrue();

        listing.MarkRetentionNotice(due.AddDays(-7));
        ListingRetention.IsInWarningWindow(listing, due.AddDays(-6)).ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-1/S3")]
    public void ScrubForPurge_ErasesTheComment_AndResolvesAnOpenReportAsListingDeleted()
    {
        var report = ListingReport.Create(Guid.NewGuid(), ListingBuilder.ListingId, Guid.NewGuid(), ReportReason.SpamOrScam, "this is my neighbour's dog", ListingBuilder.Now);

        report.ScrubForPurge(_closedAt);

        report.Comment.ShouldBeNull();
        report.ResolvedAt.ShouldBe(_closedAt);
        report.Resolution.ShouldBe(ReportResolution.ListingDeleted);
        ((byte)ReportResolution.ListingDeleted).ShouldBe((byte)4);
    }

    [Fact]
    public void ScrubForPurge_OnAResolvedReport_KeepsTheResolution_AndTwiceChangesNothing()
    {
        var report = ListingReport.Create(Guid.NewGuid(), ListingBuilder.ListingId, Guid.NewGuid(), ReportReason.SpamOrScam, "text", ListingBuilder.Now);
        report.Resolve(ReportResolution.Dismissed, ListingBuilder.Now.AddHours(1));

        report.ScrubForPurge(_closedAt);
        report.ScrubForPurge(_closedAt.AddDays(1));

        report.Comment.ShouldBeNull();
        report.Resolution.ShouldBe(ReportResolution.Dismissed);
        report.ResolvedAt.ShouldBe(ListingBuilder.Now.AddHours(1));
    }

    [Fact]
    public void ListingCreation_Record_KeepsOnlyIdsAndTime()
    {
        var creation = ListingCreation.Record(ListingBuilder.ListingId, ListingBuilder.AuthorId, _closedAt);

        creation.ListingId.ShouldBe(ListingBuilder.ListingId);
        creation.AuthorId.ShouldBe(ListingBuilder.AuthorId);
        creation.CreatedAt.ShouldBe(_closedAt);
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-5/S2")]
    public void InitRetention_GivesALegacyClosedListingTheFloor_NeverTheOriginalPastDate()
    {
        var listing = ClosedListing(_closedAt.AddMonths(-9));
        typeof(Listing).GetProperty(nameof(Listing.RetentionDueAt))!.SetValue(listing, null);

        listing.InitRetention(_closedAt, TimeSpan.FromDays(30)).ShouldBeTrue();

        listing.RetentionDueAt.ShouldBe(_closedAt.AddDays(30));
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-5/S2")]
    public void InitRetention_KeepsAnExistingDate_AndIgnoresActiveRemovedAndDeleted()
    {
        var dated = ClosedListing();
        var due = dated.RetentionDueAt;
        dated.InitRetention(_closedAt.AddYears(2), TimeSpan.FromDays(30)).ShouldBeFalse();
        dated.RetentionDueAt.ShouldBe(due);

        ListingBuilder.Created().InitRetention(_closedAt, TimeSpan.FromDays(30)).ShouldBeFalse();

        var deleted = ClosedListing();
        typeof(Listing).GetProperty(nameof(Listing.RetentionDueAt))!.SetValue(deleted, null);
        deleted.Delete(_closedAt.AddDays(1));
        deleted.InitRetention(_closedAt, TimeSpan.FromDays(30)).ShouldBeFalse();
    }
}
