using Main.Application.Abstractions;
using Main.Application.Moderation;
using Main.Application.Results;
using Main.Domain;
using Main.Domain.Listings;
using Main.Domain.Moderation;
using Main.UnitTests.TestSupport;
using Microsoft.Extensions.Logging.Testing;
using Moq;

namespace Main.UnitTests.Application;

/// <summary>Remove, restore and dismiss (D6; US-7/S1 to S4, S6, US-3/S6): one transaction, one audit entry, nothing on a refusal.</summary>
public sealed class ModerationHandlersTests : IDisposable
{
    private readonly ModerationFixture _fixture = new();

    public void Dispose() => _fixture.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // ---- remove ----

    [Fact]
    [Trait("AC", "FEAT-005/US-7/S1")]
    public async Task Remove_AReportedActiveListing_IsRemovedItsReportsAreResolvedAndOneAuditEntryIsWritten()
    {
        var listing = ModerationFixture.StoredListing();
        var reports = new[] { ModerationFixture.OpenReport(), ModerationFixture.OpenReport(ReportReason.SpamOrScam), ModerationFixture.OpenReport(ReportReason.Other) };
        _fixture.WithStored(listing, reports).WithStaffView(listing);

        var result = await _fixture.Remove().HandleAsync(ModerationFixture.Command("  Offensive content  "), Ct);

        result.Status.ShouldBe(ResultStatus.Ok);
        listing.Status.ShouldBe(ListingStatus.Removed);
        listing.RemovalReason.ShouldBe("Offensive content");
        listing.RemovedAt.ShouldBe(ListingBuilder.Now);
        reports.ShouldAllBe(report => !report.IsOpen && report.Resolution == ReportResolution.Removed && report.ResolvedAt == ListingBuilder.Now);

        var entry = _fixture.AuditEntries.ShouldHaveSingleItem();
        entry.Action.ShouldBe(ModerationActionKind.Removed);
        entry.ListingId.ShouldBe(listing.Id);
        entry.ActorUserId.ShouldBe(ModerationFixture.Moderator);
        entry.ActorEmail.ShouldBe(ModerationFixture.ModeratorEmail);
        entry.Reason.ShouldBe("Offensive content");
        entry.OccurredAt.ShouldBe(ListingBuilder.Now);
        _fixture.Journal.ShouldBe(["save"]);
        _fixture.Commits.ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-7/S1")]
    public async Task Remove_ReturnsTheStaffViewWithTheExactLocationTheAuthorEmailTheRemovalAndTheReports()
    {
        var listing = ModerationFixture.StoredListing();
        _fixture.WithStored(listing, [ModerationFixture.OpenReport()]).WithStaffView(
            listing,
            [new StaffReportRow(Guid.NewGuid(), ReportReason.OffensiveContent, "bad", "reporter@example.com", ListingBuilder.Now, ListingBuilder.Now, ReportResolution.Removed)],
            [new AuditRow(ModerationActionKind.Removed, "Offensive content", ModerationFixture.ModeratorEmail, ListingBuilder.Now)]);

        var result = await _fixture.Remove().HandleAsync(ModerationFixture.Command(), Ct);

        var view = result.Value;
        view.Listing.Status.ShouldBe(ListingStatus.Removed);
        view.Listing.IsStaff.ShouldBeTrue();
        view.Listing.IsAuthor.ShouldBeFalse();
        view.Listing.AuthorOnly.ShouldBeNull();
        var staff = view.Listing.StaffOnly.ShouldNotBeNull();
        staff.AuthorEmail.ShouldBe(ModerationFixture.AuthorEmail);
        staff.ExactLatitude.ShouldBe(listing.Location.Latitude);
        staff.RemovalReason.ShouldBe("Offensive content");
        view.Reports.ShouldHaveSingleItem().ReporterEmail.ShouldBe("reporter@example.com");
        view.Audit.ShouldHaveSingleItem().ActorEmail.ShouldBe(ModerationFixture.ModeratorEmail);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-7/S1")]
    public async Task Remove_AClosedListing_IsAllowed()
    {
        var listing = ModerationFixture.StoredListing(ListingStatus.Closed);
        _fixture.WithStored(listing, [ModerationFixture.OpenReport()]).WithStaffView(listing);

        var result = await _fixture.Remove().HandleAsync(ModerationFixture.Command(), Ct);

        result.Status.ShouldBe(ResultStatus.Ok);
        listing.Status.ShouldBe(ListingStatus.Removed);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-7/S6")]
    public async Task Remove_AListingNobodyReported_IsAllowedAndWritesTheAuditEntry()
    {
        var listing = ModerationFixture.StoredListing();
        _fixture.WithStored(listing, []).WithStaffView(listing);

        var result = await _fixture.Remove().HandleAsync(ModerationFixture.Command("Spam"), Ct);

        result.Status.ShouldBe(ResultStatus.Ok);
        listing.Status.ShouldBe(ListingStatus.Removed);
        _fixture.AuditEntries.ShouldHaveSingleItem().Action.ShouldBe(ModerationActionKind.Removed);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-7/S1")]
    public async Task Remove_AlreadyRemoved_Is409NotRemovableAndNothingIsWritten()
    {
        var listing = ModerationFixture.StoredListing(ListingStatus.Removed);
        _fixture.WithStored(listing, []);

        var result = await _fixture.Remove().HandleAsync(ModerationFixture.Command(), Ct);

        result.Status.ShouldBe(ResultStatus.Conflict);
        result.Code.ShouldBe(DomainErrorCodes.ListingNotRemovable);
        _fixture.AuditEntries.ShouldBeEmpty();
        _fixture.Journal.ShouldBeEmpty();
        _fixture.Commits.ShouldBe(0);
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-7/S4")]
    [InlineData(null, "reason.required")]
    [InlineData("", "reason.required")]
    [InlineData("   ", "reason.required")]
    public async Task Remove_WithoutAReason_IsA400AndNothingIsLoadedOrChanged(string? reason, string code)
    {
        var result = await _fixture.Remove().HandleAsync(ModerationFixture.Command(reason), Ct);

        result.Status.ShouldBe(ResultStatus.Invalid);
        result.Errors["reason"].ShouldBe([code]);
        _fixture.UnitOfWork.VerifyNoOtherCalls();
        _fixture.Listings.VerifyNoOtherCalls();
        _fixture.Audit.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-7/S4")]
    public async Task Remove_ReasonLongerThan500_IsA400_Exactly500IsAccepted()
    {
        var tooLong = await _fixture.Remove().HandleAsync(ModerationFixture.Command(new string('x', 501)), Ct);
        tooLong.Status.ShouldBe(ResultStatus.Invalid);
        tooLong.Errors["reason"].ShouldBe(["reason.too-long"]);
        _fixture.UnitOfWork.VerifyNoOtherCalls();

        var listing = ModerationFixture.StoredListing();
        _fixture.WithStored(listing, []).WithStaffView(listing);
        var accepted = await _fixture.Remove().HandleAsync(ModerationFixture.Command(new string('x', 500)), Ct);
        accepted.Status.ShouldBe(ResultStatus.Ok);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-7/S1")]
    public async Task Remove_UnknownOrDeletedListing_Is404AndNothingIsWritten()
    {
        _fixture.WithStored(null);
        (await _fixture.Remove().HandleAsync(ModerationFixture.Command(), Ct)).Status.ShouldBe(ResultStatus.NotFound);

        var deleted = ModerationFixture.StoredListing();
        deleted.Delete(ListingBuilder.Now);
        _fixture.Listings.Setup(l => l.GetForUpdateAsync(ListingBuilder.ListingId, It.IsAny<CancellationToken>())).ReturnsAsync(deleted);
        (await _fixture.Remove().HandleAsync(ModerationFixture.Command(), Ct)).Status.ShouldBe(ResultStatus.NotFound);

        _fixture.AuditEntries.ShouldBeEmpty();
        _fixture.Journal.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-7/S1")]
    public async Task Remove_WhenTwoModeratorsActAtOnce_TheLoserGets409Modified()
    {
        var listing = ModerationFixture.StoredListing();
        _fixture.WithStored(listing, [ModerationFixture.OpenReport()], saveFailure: new ListingConcurrencyException());

        var result = await _fixture.Remove().HandleAsync(ModerationFixture.Command(), Ct);

        result.Status.ShouldBe(ResultStatus.Conflict);
        result.Code.ShouldBe(DomainErrorCodes.ListingModified);
        _fixture.Commits.ShouldBe(0);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-7/S1")]
    public async Task Remove_WhenTheDatabaseFails_Is503AndTheLogCarriesTheExceptionTypeOnly()
    {
        var listing = ModerationFixture.StoredListing();
        _fixture.WithStored(listing, [], saveFailure: new InvalidOperationException("Server=tcp:secret;user=sa"));

        var result = await _fixture.Remove().HandleAsync(ModerationFixture.Command("Reason text that must not be logged"), Ct);

        result.Status.ShouldBe(ResultStatus.Unavailable);
        result.Code.ShouldBe(ResultCodes.DatabaseUnavailable);
        var log = _fixture.Logger.Collector.GetSnapshot().Single(record => record.Id.Id == 8505);
        log.Message.ShouldContain(nameof(InvalidOperationException));
        log.Message.ShouldNotContain("secret");
        log.Message.ShouldNotContain("Reason text");
        log.Message.ShouldNotContain(ModerationFixture.ModeratorEmail);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-7/S1")]
    public async Task Remove_LogsIdsAndCountsOnly()
    {
        var listing = ModerationFixture.StoredListing();
        _fixture.WithStored(listing, [ModerationFixture.OpenReport(), ModerationFixture.OpenReport()]).WithStaffView(listing);

        await _fixture.Remove().HandleAsync(ModerationFixture.Command("Secret reason text"), Ct);

        var log = _fixture.Logger.Collector.GetSnapshot().Single(record => record.Id.Id == 8501);
        log.Message.ShouldContain(listing.Id.ToString());
        log.Message.ShouldContain(ModerationFixture.Moderator.ToString());
        log.Message.ShouldContain("2 reports");
        log.Message.ShouldNotContain("Secret reason");
        log.Message.ShouldNotContain("@");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-7/S1")]
    public async Task Remove_RetriedAfterALostCommitAnswer_IsSuccessAndWritesNothingTwice()
    {
        var first = ModerationFixture.StoredListing();
        var second = ModerationFixture.StoredListing(ListingStatus.Removed);
        _fixture.WithStored(first, [ModerationFixture.OpenReport()]).WithStaffView(first);
        _fixture.Listings.SetupSequence(l => l.GetForUpdateAsync(ListingBuilder.ListingId, It.IsAny<CancellationToken>())).ReturnsAsync(first).ReturnsAsync(second);
        _fixture.UnitOfWork.Setup(u => u.RunAsync(It.IsAny<Func<CancellationToken, Task<bool>>>(), It.IsAny<CancellationToken>()))
            .Returns<Func<CancellationToken, Task<bool>>, CancellationToken>(async (operation, token) =>
            {
                await operation(token);
                await operation(token);
            });

        var result = await _fixture.Remove().HandleAsync(ModerationFixture.Command(), Ct);

        result.Status.ShouldBe(ResultStatus.Ok);
        _fixture.AuditEntries.ShouldHaveSingleItem();
        _fixture.Journal.ShouldBe(["save"]);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-7/S1")]
    public async Task Remove_RetryFindsTheListingRemovedByAnotherModerator_Is409AndWritesNoAuditEntry()
    {
        var first = ModerationFixture.StoredListing();
        var removedByOther = ModerationFixture.StoredListing(ListingStatus.Removed);
        _fixture.WithStored(first, [ModerationFixture.OpenReport()]).WithStaffView(first);
        _fixture.Listings.SetupSequence(l => l.GetForUpdateAsync(ListingBuilder.ListingId, It.IsAny<CancellationToken>())).ReturnsAsync(first).ReturnsAsync(removedByOther);
        _fixture.Audit.Setup(a => a.ExistsAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(false);
        _fixture.UnitOfWork.Setup(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .Returns(() => Task.FromException(new TimeoutException("the commit answer was lost")));
        var attempt = 0;
        _fixture.UnitOfWork.Setup(u => u.RunAsync(It.IsAny<Func<CancellationToken, Task<bool>>>(), It.IsAny<CancellationToken>()))
            .Returns<Func<CancellationToken, Task<bool>>, CancellationToken>(async (operation, token) =>
            {
                try
                {
                    await operation(token);
                }
                catch (TimeoutException)
                {
                    attempt++;
                }

                await operation(token);
            });

        var result = await _fixture.Remove().HandleAsync(ModerationFixture.Command(), Ct);

        attempt.ShouldBe(1);
        result.Status.ShouldBe(ResultStatus.Conflict);
        result.Code.ShouldBe(DomainErrorCodes.ListingModified);
        _fixture.Commits.ShouldBe(0);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-7/S3")]
    public async Task Dismiss_TouchesTheListingSoItsRowVersionMoves()
    {
        var listing = ModerationFixture.StoredListing();
        var before = listing.UpdatedAt;
        _fixture.WithStored(listing, [ModerationFixture.OpenReport()]).WithStaffView(listing);

        (await _fixture.Dismiss().HandleAsync(ModerationFixture.Command("Reviewed, content is fine"), Ct)).Status.ShouldBe(ResultStatus.Ok);

        listing.UpdatedAt.ShouldBeGreaterThan(before);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-7/S3")]
    public async Task Dismiss_WhenAnotherModeratorChangedTheListingFirst_Is409AndNothingIsCommitted()
    {
        var listing = ModerationFixture.StoredListing();
        _fixture.WithStored(listing, [ModerationFixture.OpenReport()], saveFailure: new ListingConcurrencyException());

        var result = await _fixture.Dismiss().HandleAsync(ModerationFixture.Command("Reviewed, content is fine"), Ct);

        result.Status.ShouldBe(ResultStatus.Conflict);
        result.Code.ShouldBe(DomainErrorCodes.ListingModified);
        _fixture.Commits.ShouldBe(0);
    }

    // ---- restore ----

    [Fact]
    [Trait("AC", "FEAT-005/US-7/S2")]
    public async Task Restore_ARemovedListing_IsActiveAgainItsReportsAreResolvedAndTheAuditEntryIsWritten()
    {
        var listing = ModerationFixture.StoredListing(ListingStatus.Removed);
        var reports = new[] { ModerationFixture.OpenReport() };
        _fixture.WithStored(listing, reports).WithStaffView(listing);

        var result = await _fixture.Restore().HandleAsync(ModerationFixture.Command("Reviewed, content is fine"), Ct);

        result.Status.ShouldBe(ResultStatus.Ok);
        listing.Status.ShouldBe(ListingStatus.Active);
        listing.RemovalReason.ShouldBeNull();
        reports.Single().Resolution.ShouldBe(ReportResolution.Restored);
        var entry = _fixture.AuditEntries.ShouldHaveSingleItem();
        entry.Action.ShouldBe(ModerationActionKind.Restored);
        entry.Reason.ShouldBe("Reviewed, content is fine");
        _fixture.Commits.ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-006/US-1/S1")]
    public async Task Restore_ActiveBefore_TakesTheLockThenCountsThenRestoresAsActiveWithAuditOutcome()
    {
        var listing = ModerationFixture.StoredListing(ListingStatus.Removed);
        _fixture.WithStored(listing).WithStaffView(listing);
        _fixture.ActiveCount = 19;

        var result = await _fixture.Restore().HandleAsync(ModerationFixture.Command("Reviewed, content is fine"), Ct);

        result.Status.ShouldBe(ResultStatus.Ok);
        result.Value.ActionNotice.ShouldBeNull();
        listing.Status.ShouldBe(ListingStatus.Active);
        _fixture.QuotaSteps.ShouldBe(["lock", "count"]);
        var entry = _fixture.AuditEntries.ShouldHaveSingleItem();
        entry.ResultingStatus.ShouldBe(ListingStatus.Active);
        entry.ActiveLimitApplied.ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-006/US-1/S2")]
    public async Task Restore_ClosedBefore_StaysClosedAndSkipsTheCount()
    {
        var listing = ModerationFixture.StoredListing(ListingStatus.Removed, ListingStatus.Closed);
        _fixture.WithStored(listing).WithStaffView(listing);
        _fixture.ActiveCount = 20;

        var result = await _fixture.Restore().HandleAsync(ModerationFixture.Command("Reviewed, content is fine"), Ct);

        result.Status.ShouldBe(ResultStatus.Ok);
        result.Value.ActionNotice.ShouldBeNull();
        listing.Status.ShouldBe(ListingStatus.Closed);
        _fixture.QuotaSteps.ShouldBe(["lock"]);
        var entry = _fixture.AuditEntries.ShouldHaveSingleItem();
        entry.ResultingStatus.ShouldBe(ListingStatus.Closed);
        entry.ActiveLimitApplied.ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-006/US-1/S3")]
    public async Task Restore_ActiveBeforeButTheCapIsFull_ComesBackClosedWithTheNoticeAndTheCapFlag()
    {
        var listing = ModerationFixture.StoredListing(ListingStatus.Removed);
        _fixture.WithStored(listing).WithStaffView(listing);
        _fixture.ActiveCount = 20;

        var result = await _fixture.Restore().HandleAsync(ModerationFixture.Command("Reviewed, content is fine"), Ct);

        result.Status.ShouldBe(ResultStatus.Ok);
        result.Value.ActionNotice.ShouldBe(StaffListingView.RestoredAsClosedActiveLimit);
        listing.Status.ShouldBe(ListingStatus.Closed);
        var entry = _fixture.AuditEntries.ShouldHaveSingleItem();
        entry.ResultingStatus.ShouldBe(ListingStatus.Closed);
        entry.ActiveLimitApplied.ShouldBeTrue();
        var log = _fixture.Logger.Collector.GetSnapshot().Single(record => record.Id.Id == 8502);
        log.Message.ShouldContain("Closed");
        log.Message.ShouldContain("True");
    }

    [Fact]
    [Trait("AC", "FEAT-006/US-1/S4")]
    public async Task Restore_UnknownStatusBefore_ComesBackClosedWithoutCountingOrNotice()
    {
        var listing = ModerationFixture.StoredListing(ListingStatus.Removed);
        typeof(Listing).GetProperty(nameof(Listing.StatusBeforeRemoval))!.SetValue(listing, null);
        _fixture.WithStored(listing).WithStaffView(listing);

        var result = await _fixture.Restore().HandleAsync(ModerationFixture.Command("Reviewed, content is fine"), Ct);

        result.Status.ShouldBe(ResultStatus.Ok);
        result.Value.ActionNotice.ShouldBeNull();
        listing.Status.ShouldBe(ListingStatus.Closed);
        _fixture.QuotaSteps.ShouldBe(["lock"]);
        _fixture.AuditEntries.ShouldHaveSingleItem().ResultingStatus.ShouldBe(ListingStatus.Closed);
    }

    [Fact]
    [Trait("AC", "FEAT-006/US-1/S3")]
    public async Task Restore_RetryThatFindsItsOwnEntry_StillReturnsTheNoticeAndLogsTheStoredOutcome()
    {
        var listing = ModerationFixture.StoredListing(ListingStatus.Removed);
        var stored = new AuditRow(ModerationActionKind.Restored, "Fine", ModerationFixture.ModeratorEmail, ListingBuilder.Now, ListingStatus.Closed, true);
        _fixture.WithStored(listing).WithStaffView(listing, null, [stored]);
        _fixture.ActiveCount = 20;
        _fixture.UnitTestRunTwice();

        var result = await _fixture.Restore().HandleAsync(ModerationFixture.Command("Reviewed, content is fine"), Ct);

        result.Status.ShouldBe(ResultStatus.Ok);
        result.Value.ActionNotice.ShouldBe(StaffListingView.RestoredAsClosedActiveLimit);
        var log = _fixture.Logger.Collector.GetSnapshot().Single(record => record.Id.Id == 8502);
        log.Message.ShouldContain("Closed");
        log.Message.ShouldNotContain("unknown");
    }

    [Fact]
    [Trait("AC", "FEAT-006/US-1/S3")]
    public async Task Restore_TheQuotaLockTimesOut_Is409TryAgainAndNothingIsWritten()
    {
        var listing = ModerationFixture.StoredListing(ListingStatus.Removed);
        _fixture.WithStored(listing);
        _fixture.LockGranted = false;

        var result = await _fixture.Restore().HandleAsync(ModerationFixture.Command("Reviewed, content is fine"), Ct);

        result.Status.ShouldBe(ResultStatus.Conflict);
        result.Code.ShouldBe(ResultCodes.TryAgain);
        listing.Status.ShouldBe(ListingStatus.Removed);
        _fixture.AuditEntries.ShouldBeEmpty();
        _fixture.QuotaSteps.ShouldBe(["lock"]);
    }

    [Fact]
    [Trait("AC", "FEAT-006/US-1/S1")]
    public async Task Remove_WritesTheAuditEntryWithResultingStatusRemoved_WithoutTheQuotaLock()
    {
        var listing = ModerationFixture.StoredListing();
        _fixture.WithStored(listing).WithStaffView(listing);

        await _fixture.Remove().HandleAsync(ModerationFixture.Command(), Ct);

        _fixture.AuditEntries.ShouldHaveSingleItem().ResultingStatus.ShouldBe(ListingStatus.Removed);
        _fixture.QuotaSteps.ShouldBeEmpty();
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-7/S2")]
    [InlineData(ListingStatus.Active)]
    [InlineData(ListingStatus.Closed)]
    public async Task Restore_AListingThatIsNotRemoved_Is409NotRemovedAndNothingIsWritten(ListingStatus status)
    {
        var listing = ModerationFixture.StoredListing(status);
        _fixture.WithStored(listing, [ModerationFixture.OpenReport()]);

        var result = await _fixture.Restore().HandleAsync(ModerationFixture.Command(), Ct);

        result.Status.ShouldBe(ResultStatus.Conflict);
        result.Code.ShouldBe(DomainErrorCodes.ListingNotRemoved);
        _fixture.AuditEntries.ShouldBeEmpty();
        _fixture.Journal.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-7/S4")]
    public async Task Restore_WithoutAReason_IsA400()
    {
        var result = await _fixture.Restore().HandleAsync(ModerationFixture.Command(null), Ct);

        result.Status.ShouldBe(ResultStatus.Invalid);
        result.Errors["reason"].ShouldBe(["reason.required"]);
    }

    // ---- dismiss ----

    [Fact]
    [Trait("AC", "FEAT-005/US-7/S3")]
    public async Task Dismiss_TwoOpenReports_StayActiveLeaveTheQueueAndAreResolvedDismissed()
    {
        var listing = ModerationFixture.StoredListing();
        var reports = new[] { ModerationFixture.OpenReport(), ModerationFixture.OpenReport(ReportReason.WrongOrFake) };
        _fixture.WithStored(listing, reports).WithStaffView(listing);

        var result = await _fixture.Dismiss().HandleAsync(ModerationFixture.Command("Reviewed, content is fine"), Ct);

        result.Status.ShouldBe(ResultStatus.Ok);
        listing.Status.ShouldBe(ListingStatus.Active);
        listing.UpdatedAt.ShouldBe(ListingBuilder.Now.AddTicks(1), "only the row version moves (the listing is touched); its content is unchanged");
        reports.ShouldAllBe(report => report.Resolution == ReportResolution.Dismissed);
        _fixture.AuditEntries.ShouldHaveSingleItem().Action.ShouldBe(ModerationActionKind.ReportsDismissed);
        _fixture.Journal.ShouldBe(["save"]);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-7/S3")]
    public async Task Dismiss_NoOpenReports_Is409NoOpenReportsAndNothingIsWritten()
    {
        _fixture.WithStored(ModerationFixture.StoredListing(), []);

        var result = await _fixture.Dismiss().HandleAsync(ModerationFixture.Command(), Ct);

        result.Status.ShouldBe(ResultStatus.Conflict);
        result.Code.ShouldBe(ResultCodes.NoOpenReports);
        _fixture.AuditEntries.ShouldBeEmpty();
        _fixture.Journal.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-7/S4")]
    public async Task Dismiss_WithoutAReason_ChangesNothing()
    {
        var reports = new[] { ModerationFixture.OpenReport() };
        _fixture.WithStored(ModerationFixture.StoredListing(), reports);

        var result = await _fixture.Dismiss().HandleAsync(ModerationFixture.Command("  "), Ct);

        result.Status.ShouldBe(ResultStatus.Invalid);
        reports.Single().IsOpen.ShouldBeTrue();
        _fixture.AuditEntries.ShouldBeEmpty();
    }

    // ---- the author's view of a removed listing (US-3/S6) ----

    [Fact]
    [Trait("AC", "FEAT-005/US-3/S6")]
    public void ARemovedListing_ShowsItsAuthorTheReasonAndStatus_AndNoWayToEditOrReopen()
    {
        var listing = ModerationFixture.StoredListing();
        listing.Remove("Offensive content", ListingBuilder.Now);

        var view = Main.Application.Listings.Details.ListingViews.ForAuthor(listing);

        view.Status.ShouldBe(ListingStatus.Removed);
        view.AuthorOnly!.RemovalReason.ShouldBe("Offensive content");
        view.AuthorOnly.RemovedAt.ShouldBe(ListingBuilder.Now);
        Should.Throw<DomainException>(() => listing.Reopen(ListingBuilder.Now)).Code.ShouldBe(DomainErrorCodes.ListingNotClosed);
    }

    // ---- staff detail ----

    [Fact]
    [Trait("AC", "FEAT-005/US-5/S5")]
    [Trait("AC", "FEAT-005/US-7/S6")]
    public async Task StaffListing_OfARemovedListing_ShowsTheExactLocationAndTheRemovalReason()
    {
        var listing = ModerationFixture.StoredListing(ListingStatus.Removed);
        _fixture.WithStaffView(listing);

        var result = await new GetStaffListingHandler(_fixture.ListingQueries.Object, _fixture.ModerationQueries.Object).HandleAsync(listing.Id, Ct);

        result.Status.ShouldBe(ResultStatus.Ok);
        result.Value.Listing.StaffOnly!.RemovalReason.ShouldBe("Earlier removal");
        result.Value.Listing.StaffOnly.ExactLatitude.ShouldBe(listing.Location.Latitude);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-7/S6")]
    public async Task StaffListing_WhenAListReachesTheCap_CarriesTheTotalsOfAll()
    {
        var listing = ModerationFixture.StoredListing();
        var reports = Enumerable.Range(0, StaffListLimits.Max)
            .Select(i => new StaffReportRow(Guid.NewGuid(), ReportReason.Other, null, null, ListingBuilder.Now.AddMinutes(-i), null, null))
            .ToList();
        _fixture.WithStaffView(listing, reports);
        _fixture.ModerationQueries.Setup(q => q.GetTotalsAsync(listing.Id, It.IsAny<CancellationToken>())).ReturnsAsync(new StaffListTotals(180, 3));

        var result = await new GetStaffListingHandler(_fixture.ListingQueries.Object, _fixture.ModerationQueries.Object).HandleAsync(listing.Id, Ct);

        result.Value.Reports.Count.ShouldBe(50);
        result.Value.ReportsInAll.ShouldBe(180);
        result.Value.AuditInAll.ShouldBe(3);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-7/S6")]
    public async Task StaffListing_BelowTheCap_NeverAsksForTotals()
    {
        var listing = ModerationFixture.StoredListing();
        _fixture.WithStaffView(listing, [ModerationFixture.OpenReport() is var r ? new StaffReportRow(r.Id, r.Reason, null, null, r.CreatedAt, null, null) : null!]);

        var result = await new GetStaffListingHandler(_fixture.ListingQueries.Object, _fixture.ModerationQueries.Object).HandleAsync(listing.Id, Ct);

        result.Value.ReportsInAll.ShouldBe(1);
        _fixture.ModerationQueries.Verify(q => q.GetTotalsAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-7/S6")]
    public async Task StaffListing_UnknownDeletedOrWithoutAuthorRow_Is404()
    {
        var handler = new GetStaffListingHandler(_fixture.ListingQueries.Object, _fixture.ModerationQueries.Object);

        _fixture.ListingQueries.Setup(q => q.GetPublicAsync(ListingBuilder.ListingId, It.IsAny<CancellationToken>())).ReturnsAsync((PublicListingRow?)null);
        (await handler.HandleAsync(ListingBuilder.ListingId, Ct)).Status.ShouldBe(ResultStatus.NotFound);

        _fixture.ListingQueries.Setup(q => q.GetPublicAsync(ListingBuilder.ListingId, It.IsAny<CancellationToken>())).ReturnsAsync(RowBuilder.Public(isDeleted: true));
        (await handler.HandleAsync(ListingBuilder.ListingId, Ct)).Status.ShouldBe(ResultStatus.NotFound);

        _fixture.ListingQueries.Setup(q => q.GetPublicAsync(ListingBuilder.ListingId, It.IsAny<CancellationToken>())).ReturnsAsync(RowBuilder.Public());
        _fixture.ListingQueries.Setup(q => q.GetAuthorOnlyAsync(ListingBuilder.ListingId, ListingBuilder.AuthorId, It.IsAny<CancellationToken>())).ReturnsAsync((AuthorOnlyRow?)null);
        (await handler.HandleAsync(ListingBuilder.ListingId, Ct)).Status.ShouldBe(ResultStatus.NotFound);
    }

    // ---- queue ----

    [Fact]
    [Trait("AC", "FEAT-005/US-7/S5")]
    public async Task Queue_PassesThePageToThePortAndReturnsItsOrderUnchanged()
    {
        var rows = new[]
        {
            new ModerationQueueRow(Guid.NewGuid(), "Found cat - Antakalnis", ListingType.Found, Species.Cat, ListingStatus.Active, 3, ListingBuilder.Now, [new ReasonCount(ReportReason.OffensiveContent, 2), new ReasonCount(ReportReason.Other, 1)]),
            new ModerationQueueRow(Guid.NewGuid(), "Lost dog - Zverynas", ListingType.Lost, Species.Dog, ListingStatus.Closed, 1, ListingBuilder.Now.AddHours(-1), [new ReasonCount(ReportReason.SpamOrScam, 1)]),
        };
        _fixture.ModerationQueries.Setup(q => q.GetQueueAsync(2, 20, It.IsAny<CancellationToken>())).ReturnsAsync(new ModerationQueuePage(rows, 41));

        var result = await new GetModerationQueueHandler(new GetModerationQueueValidator(), _fixture.ModerationQueries.Object).HandleAsync(new GetModerationQueueQuery(2, 20), Ct);

        result.Value.Items.ShouldBe(rows);
        (result.Value.Page, result.Value.PageSize, result.Value.Total).ShouldBe((2, 20, 41));
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-7/S5")]
    public async Task Queue_WithNoReports_IsAnEmptyPage()
    {
        _fixture.ModerationQueries.Setup(q => q.GetQueueAsync(1, 20, It.IsAny<CancellationToken>())).ReturnsAsync(new ModerationQueuePage([], 0));

        var result = await new GetModerationQueueHandler(new GetModerationQueueValidator(), _fixture.ModerationQueries.Object).HandleAsync(new GetModerationQueueQuery(1, 20), Ct);

        result.Status.ShouldBe(ResultStatus.Ok);
        result.Value.Items.ShouldBeEmpty();
        result.Value.Total.ShouldBe(0);
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-7/S5")]
    [InlineData(0, 20, "page")]
    [InlineData(1001, 20, "page")]
    [InlineData(1, 0, "pageSize")]
    [InlineData(1, 51, "pageSize")]
    [InlineData(1, 500, "pageSize")]
    public async Task Queue_PageOrSizeOutOfRange_IsA400AndThePortIsNotCalled(int page, int size, string field)
    {
        var result = await new GetModerationQueueHandler(new GetModerationQueueValidator(), _fixture.ModerationQueries.Object).HandleAsync(new GetModerationQueueQuery(page, size), Ct);

        result.Status.ShouldBe(ResultStatus.Invalid);
        result.Errors.ShouldContainKey(field);
        _fixture.ModerationQueries.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-7/S5")]
    public async Task Queue_BoundaryValues_AreAccepted()
    {
        _fixture.ModerationQueries.Setup(q => q.GetQueueAsync(1000, 50, It.IsAny<CancellationToken>())).ReturnsAsync(new ModerationQueuePage([], 0));

        var result = await new GetModerationQueueHandler(new GetModerationQueueValidator(), _fixture.ModerationQueries.Object).HandleAsync(new GetModerationQueueQuery(1000, 50), Ct);

        result.Status.ShouldBe(ResultStatus.Ok);
    }

    [Fact]
    public void Command_ToString_RedactsTheEmailAndTheReason()
    {
        ModerationFixture.Command("secret reason").ToString().ShouldBe("[redacted]");
    }
}
