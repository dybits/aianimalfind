using Main.Domain;
using Main.Domain.Listings;
using Main.Domain.Moderation;
using Main.UnitTests.TestSupport;

namespace Main.UnitTests.Domain;

/// <summary>Remove and restore on the listing aggregate, reports and the audit entry (D1; US-6, US-7).</summary>
public sealed class ModerationDomainTests
{
    private static readonly DateTimeOffset _later = ListingBuilder.Now.AddHours(3);

    private static Listing ActiveListing() => Listing.Create(ListingBuilder.New(ListingType.Found, photos: 1), ListingBuilder.Now);

    // --- Listing.Remove / Restore ------------------------------------------------------------------------------------------------

    [Fact]
    [Trait("AC", "FEAT-005/US-7/S1")]
    public void Remove_AnActiveListing_IsRemovedWithTheTrimmedReasonAndTime()
    {
        var listing = ActiveListing();

        listing.Remove("  Offensive content  ", _later);

        listing.Status.ShouldBe(ListingStatus.Removed);
        listing.RemovalReason.ShouldBe("Offensive content");
        listing.RemovedAt.ShouldBe(_later);
        listing.UpdatedAt.ShouldBe(_later);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-7/S1")]
    public void Remove_AClosedListing_IsAllowedAndKeepsTheCloseReasonForARestore()
    {
        var listing = ActiveListing();
        listing.Close(CloseReason.Reunited, ListingBuilder.Now.AddHours(1));

        listing.Remove("Spam", _later);

        listing.Status.ShouldBe(ListingStatus.Removed);
        listing.CloseReason.ShouldBe(CloseReason.Reunited);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-7/S1")]
    public void Remove_KeepsTheContactConsentForARestore()
    {
        var listing = ActiveListing();
        listing.SetContact(showEmail: true, phone: "+37060000000");

        listing.Remove("Spam", _later);

        listing.ShowEmail.ShouldBeTrue();
        listing.ContactPhone.ShouldBe("+37060000000");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-7/S1")]
    public void Remove_ARemovedListing_IsAConflictNotRemovable()
    {
        var listing = ActiveListing();
        listing.Remove("Spam", _later);

        var error = Should.Throw<DomainException>(() => listing.Remove("Again", _later.AddHours(1)));

        error.Code.ShouldBe(DomainErrorCodes.ListingNotRemovable);
        DomainErrorCodes.IsStateConflict(error.Code).ShouldBeTrue();
        listing.RemovalReason.ShouldBe("Spam");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-7/S1")]
    public void Remove_ADeletedListing_IsNotRemovable()
    {
        var listing = ActiveListing();
        listing.Delete(ListingBuilder.Now.AddHours(1));

        Should.Throw<DomainException>(() => listing.Remove("Spam", _later)).Code.ShouldBe(DomainErrorCodes.ListingNotRemovable);
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-7/S4")]
    [InlineData(null, DomainErrorCodes.ReasonRequired)]
    [InlineData("", DomainErrorCodes.ReasonRequired)]
    [InlineData("   ", DomainErrorCodes.ReasonRequired)]
    public void Remove_WithoutAReason_ChangesNothing(string? reason, string code)
    {
        var listing = ActiveListing();

        var error = Should.Throw<DomainException>(() => listing.Remove(reason, _later));

        error.Code.ShouldBe(code);
        error.Field.ShouldBe("reason");
        DomainErrorCodes.IsStateConflict(error.Code).ShouldBeFalse();
        listing.Status.ShouldBe(ListingStatus.Active);
        listing.RemovalReason.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-7/S4")]
    public void Remove_ReasonOf500Characters_IsAccepted_501_IsNot()
    {
        var accepted = ActiveListing();
        accepted.Remove(new string('x', 500), _later);
        accepted.RemovalReason!.Length.ShouldBe(500);

        var rejected = ActiveListing();
        Should.Throw<DomainException>(() => rejected.Remove(new string('x', 501), _later)).Code.ShouldBe(DomainErrorCodes.ReasonTooLong);
        rejected.Status.ShouldBe(ListingStatus.Active);
    }

    [Fact]
    [Trait("AC", "FEAT-006/US-1/S1")]
    public void Restore_ARemovedActiveListing_ReturnsToActiveWithoutRemovalData()
    {
        var listing = ActiveListing();
        listing.Remove("Spam", _later);
        listing.StatusBeforeRemoval.ShouldBe(ListingStatus.Active);
        listing.RestoresAsActive.ShouldBeTrue();

        var outcome = listing.Restore(_later.AddHours(1), activeLimitReached: false);

        outcome.ShouldBe(new RestoreOutcome(ListingStatus.Active, false));
        listing.Status.ShouldBe(ListingStatus.Active);
        listing.StatusBeforeRemoval.ShouldBeNull();
        listing.RemovalReason.ShouldBeNull();
        listing.RemovedAt.ShouldBeNull();
        listing.CloseReason.ShouldBeNull();
        listing.ClosedAt.ShouldBeNull();
        listing.UpdatedAt.ShouldBe(_later.AddHours(1));
    }

    [Fact]
    [Trait("AC", "FEAT-006/US-1/S2")]
    public void Restore_ARemovedClosedListing_StaysClosedWithItsOriginalCloseData()
    {
        var closedAt = ListingBuilder.Now.AddHours(1);
        var listing = ActiveListing();
        listing.Close(CloseReason.Reunited, closedAt);
        listing.Remove("Spam", _later);
        listing.StatusBeforeRemoval.ShouldBe(ListingStatus.Closed);
        listing.RestoresAsActive.ShouldBeFalse();

        var outcome = listing.Restore(_later.AddHours(1), activeLimitReached: true);

        outcome.ShouldBe(new RestoreOutcome(ListingStatus.Closed, false));
        listing.Status.ShouldBe(ListingStatus.Closed);
        listing.CloseReason.ShouldBe(CloseReason.Reunited);
        listing.ClosedAt.ShouldBe(closedAt);
        listing.StatusBeforeRemoval.ShouldBeNull();
        listing.RemovalReason.ShouldBeNull();
        listing.RemovedAt.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-006/US-1/S3")]
    public void Restore_AnActiveListingWhenTheCapIsFull_ComesBackClosedWithoutCloseReason()
    {
        var listing = ActiveListing();
        listing.Remove("Spam", _later);
        var restoredAt = _later.AddHours(1);

        var outcome = listing.Restore(restoredAt, activeLimitReached: true);

        outcome.ShouldBe(new RestoreOutcome(ListingStatus.Closed, true));
        listing.Status.ShouldBe(ListingStatus.Closed);
        listing.CloseReason.ShouldBeNull();
        listing.ClosedAt.ShouldBe(restoredAt);
        listing.RemovalReason.ShouldBeNull();
        listing.RemovedAt.ShouldBeNull();
        listing.StatusBeforeRemoval.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-006/US-1/S4")]
    public void Restore_ALegacyRemovedListingWithoutRecordedStatus_ComesBackClosed()
    {
        var listing = ActiveListing();
        listing.Remove("Spam", _later);
        typeof(Listing).GetProperty(nameof(Listing.StatusBeforeRemoval))!.SetValue(listing, null);
        listing.RestoresAsActive.ShouldBeFalse();
        var restoredAt = _later.AddHours(1);

        var outcome = listing.Restore(restoredAt, activeLimitReached: false);

        outcome.ShouldBe(new RestoreOutcome(ListingStatus.Closed, false));
        listing.Status.ShouldBe(ListingStatus.Closed);
        listing.CloseReason.ShouldBeNull();
        listing.ClosedAt.ShouldBe(restoredAt);
    }

    [Fact]
    [Trait("AC", "FEAT-006/US-1/S4")]
    public void Restore_ALegacyAuthorClosedListing_KeepsItsCloseReasonAndTime()
    {
        var closedAt = ListingBuilder.Now.AddHours(1);
        var listing = ActiveListing();
        listing.Close(CloseReason.Reunited, closedAt);
        listing.Remove("Spam", _later);
        typeof(Listing).GetProperty(nameof(Listing.StatusBeforeRemoval))!.SetValue(listing, null);

        listing.Restore(_later.AddHours(1), activeLimitReached: false);

        listing.Status.ShouldBe(ListingStatus.Closed);
        listing.CloseReason.ShouldBe(CloseReason.Reunited);
        listing.ClosedAt.ShouldBe(closedAt);
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-7/S2")]
    [InlineData(ListingStatus.Active)]
    [InlineData(ListingStatus.Closed)]
    public void Restore_ANonRemovedListing_IsAConflictNotRemoved(ListingStatus status)
    {
        var listing = ActiveListing();
        if (status == ListingStatus.Closed)
        {
            listing.Close(CloseReason.Reunited, ListingBuilder.Now.AddHours(1));
        }

        var error = Should.Throw<DomainException>(() => listing.Restore(_later, false));

        error.Code.ShouldBe(DomainErrorCodes.ListingNotRemoved);
        DomainErrorCodes.IsStateConflict(error.Code).ShouldBeTrue();
        listing.Status.ShouldBe(status);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-3/S6")]
    public void ARemovedListing_CannotBeEditedOrReopenedByItsAuthor()
    {
        var listing = ActiveListing();
        listing.Remove("Spam", _later);

        Should.Throw<DomainException>(() => listing.Reopen(_later)).Code.ShouldBe(DomainErrorCodes.ListingNotClosed);
        Should.Throw<DomainException>(() => listing.Close(CloseReason.Other, _later)).Code.ShouldBe(DomainErrorCodes.ListingNotActive);
    }

    // --- ListingReport ---------------------------------------------------------------------------------------------------------

    private static ListingReport NewReport(ReportReason reason = ReportReason.OffensiveContent, string? comment = null) =>
        ListingReport.Create(Guid.NewGuid(), ListingBuilder.ListingId, Guid.NewGuid(), reason, comment, ListingBuilder.Now);

    [Fact]
    [Trait("AC", "FEAT-005/US-6/S1")]
    public void Report_StartsOpen_WithTheReasonAndTrimmedComment()
    {
        var report = NewReport(ReportReason.SpamOrScam, "  looks like a scam  ");

        report.IsOpen.ShouldBeTrue();
        report.Reason.ShouldBe(ReportReason.SpamOrScam);
        report.Comment.ShouldBe("looks like a scam");
        report.CreatedAt.ShouldBe(ListingBuilder.Now);
        report.ResolvedAt.ShouldBeNull();
        report.Resolution.ShouldBeNull();
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-6/S1")]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Report_EmptyComment_IsNoComment(string? comment)
    {
        NewReport(comment: comment).Comment.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-6/S1")]
    public void Report_Comment_500IsAccepted_501Is_TooLong()
    {
        NewReport(comment: new string('c', 500)).Comment!.Length.ShouldBe(500);

        var error = Should.Throw<DomainException>(() => NewReport(comment: new string('c', 501)));

        error.Field.ShouldBe("comment");
        error.Code.ShouldBe(DomainErrorCodes.CommentTooLong);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-6/S1")]
    public void Report_UndefinedReason_IsRejected()
    {
        Should.Throw<DomainException>(() => NewReport((ReportReason)99)).Code.ShouldBe(DomainErrorCodes.ReasonInvalid);
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-7/S1")]
    [InlineData(ReportResolution.Removed)]
    [InlineData(ReportResolution.Restored)]
    [InlineData(ReportResolution.Dismissed)]
    public void Report_Resolve_RecordsTheResolutionAndTime(ReportResolution resolution)
    {
        var report = NewReport();

        report.Resolve(resolution, _later);

        report.IsOpen.ShouldBeFalse();
        report.Resolution.ShouldBe(resolution);
        report.ResolvedAt.ShouldBe(_later);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-7/S1")]
    public void Report_ResolvedTwice_KeepsTheFirstResolution()
    {
        var report = NewReport();
        report.Resolve(ReportResolution.Removed, _later);

        report.Resolve(ReportResolution.Dismissed, _later.AddHours(1));

        report.Resolution.ShouldBe(ReportResolution.Removed);
        report.ResolvedAt.ShouldBe(_later);
    }

    [Fact]
    public void Report_ReasonAndResolutionNumbers_AreTheStoredOnes()
    {
        ((int)ReportReason.OffensiveContent).ShouldBe(1);
        ((int)ReportReason.SpamOrScam).ShouldBe(2);
        ((int)ReportReason.WrongOrFake).ShouldBe(3);
        ((int)ReportReason.Other).ShouldBe(4);
        ((int)ReportResolution.Removed).ShouldBe(1);
        ((int)ReportResolution.Restored).ShouldBe(2);
        ((int)ReportResolution.Dismissed).ShouldBe(3);
        ((int)ModerationActionKind.Removed).ShouldBe(1);
        ((int)ModerationActionKind.Restored).ShouldBe(2);
        ((int)ModerationActionKind.ReportsDismissed).ShouldBe(3);
    }

    // --- ModerationAction ------------------------------------------------------------------------------------------------------

    [Fact]
    [Trait("AC", "FEAT-005/US-7/S1")]
    public void Action_RecordsActorListingActionReasonAndTime()
    {
        var actor = Guid.NewGuid();

        var action = ModerationAction.Create(Guid.NewGuid(), ListingBuilder.ListingId, actor, " mod@example.com ", ModerationActionKind.Removed, " Offensive content ", _later);

        action.ListingId.ShouldBe(ListingBuilder.ListingId);
        action.ActorUserId.ShouldBe(actor);
        action.ActorEmail.ShouldBe("mod@example.com");
        action.Action.ShouldBe(ModerationActionKind.Removed);
        action.Reason.ShouldBe("Offensive content");
        action.OccurredAt.ShouldBe(_later);
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-7/S4")]
    [InlineData("")]
    [InlineData("  ")]
    public void Action_WithoutAReason_IsRejected(string reason)
    {
        Should.Throw<DomainException>(() => ModerationAction.Create(Guid.NewGuid(), ListingBuilder.ListingId, Guid.NewGuid(), "mod@example.com", ModerationActionKind.Restored, reason, _later))
            .Code.ShouldBe(DomainErrorCodes.ReasonRequired);
    }

    [Fact]
    public void Action_WithoutAnEmailOrWithAnUndefinedKind_IsRejected()
    {
        Should.Throw<ArgumentException>(() => ModerationAction.Create(Guid.NewGuid(), ListingBuilder.ListingId, Guid.NewGuid(), " ", ModerationActionKind.Removed, "r", _later));
        Should.Throw<ArgumentOutOfRangeException>(() => ModerationAction.Create(Guid.NewGuid(), ListingBuilder.ListingId, Guid.NewGuid(), "mod@example.com", (ModerationActionKind)9, "r", _later));
    }

    [Fact]
    public void ModerationReason_Normalize_TrimsAndChecksTheLength()
    {
        ModerationReason.Normalize("  ok ").ShouldBe("ok");
        Should.Throw<DomainException>(() => ModerationReason.Normalize(null)).Code.ShouldBe(DomainErrorCodes.ReasonRequired);
        Should.Throw<DomainException>(() => ModerationReason.Normalize(new string('a', 501))).Code.ShouldBe(DomainErrorCodes.ReasonTooLong);
    }

    [Fact]
    [Trait("AC", "FEAT-006/US-1/S3")]
    public void ModerationAction_RecordsTheResultingStatusAndTheCapFlag()
    {
        var action = ModerationAction.Create(Guid.NewGuid(), ListingBuilder.ListingId, Guid.NewGuid(), "mod@example.com", ModerationActionKind.Restored, "Fine", _later, ListingStatus.Closed, activeLimitApplied: true);
        var plain = ModerationAction.Create(Guid.NewGuid(), ListingBuilder.ListingId, Guid.NewGuid(), "mod@example.com", ModerationActionKind.ReportsDismissed, "Fine", _later);

        action.ResultingStatus.ShouldBe(ListingStatus.Closed);
        action.ActiveLimitApplied.ShouldBeTrue();
        plain.ResultingStatus.ShouldBeNull();
        plain.ActiveLimitApplied.ShouldBeFalse();
        Should.Throw<ArgumentOutOfRangeException>(() => ModerationAction.Create(Guid.NewGuid(), ListingBuilder.ListingId, Guid.NewGuid(), "mod@example.com", ModerationActionKind.Restored, "r", _later, (ListingStatus)9));
    }
}
