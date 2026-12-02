using Main.Application.Abstractions;
using Main.Application.ContactRequests;
using Main.Application.Email;
using Main.Application.Listings.ChipMatching;
using Main.Application.Listings.Delete;
using Main.Application.Listings.Retention;
using Main.Application.Observability;
using Main.Domain.Listings;
using Main.UnitTests.TestSupport;
using Microsoft.Extensions.Diagnostics.Metrics.Testing;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace Main.UnitTests.Retention;

/// <summary>The retention pass (FEAT-028, US-2, US-3, US-5, BR-5 to BR-8): dating, warnings, the delete rule, boundaries, double runs, caps and what is never touched.</summary>
public sealed class RetentionPassTests : IDisposable
{
    private static readonly DateTimeOffset _closedAt = new(2026, 12, 2, 9, 30, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset _due = _closedAt.AddMonths(6);

    private readonly TestMeterFactory _meters = new();
    private readonly FakeLogger<RetentionPass> _logger = new();
    private readonly FakeTimeProvider _time = new(_due);
    private readonly RetentionOptions _options = new();
    private readonly Mock<IRetentionStore> _store = new();
    private readonly Mock<IUnitOfWork> _unitOfWork = new();
    private readonly Mock<IListingRepository> _listings = new();
    private readonly Mock<IContactRequestLifecycle> _lifecycle = new();
    private readonly Mock<IOutbox> _outbox = new();
    private readonly Mock<IListingStateSignal> _stateSignal = new();
    private readonly Mock<IEmailDispatchSignal> _mailSignal = new();
    private readonly Mock<IListingPurgePass> _purge = new();
    private readonly RecordingOutbox _mails = new();
    private readonly Dictionary<Guid, Listing> _stored = [];
    private int _commits;

    public RetentionPassTests()
    {
        _unitOfWork.Setup(u => u.RunAsync(It.IsAny<Func<CancellationToken, Task<bool>>>(), It.IsAny<CancellationToken>()))
            .Returns<Func<CancellationToken, Task<bool>>, CancellationToken>(async (operation, token) =>
            {
                if (await operation(token))
                {
                    _commits++;
                }
            });
        _unitOfWork.Setup(u => u.SaveChangesAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        _listings.Setup(l => l.GetForUpdateAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .Returns<Guid, CancellationToken>((id, _) => Task.FromResult(_stored.GetValueOrDefault(id)));
        _purge.Setup(p => p.RunAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new PurgePassResult(0, 0, false, 0, TimeSpan.Zero));
        _store.Setup(s => s.GetClosedWithoutDateAsync(It.IsAny<int>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        _store.Setup(s => s.GetAuthorsToWarnAsync(It.IsAny<DateTimeOffset>(), It.IsAny<int>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        _store.Setup(s => s.GetDueListingIdsAsync(It.IsAny<DateTimeOffset>(), It.IsAny<int>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        _store.Setup(s => s.GetDueBacklogAsync(It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).ReturnsAsync(new RetentionBacklog(0, null));
        _store.Setup(s => s.IsAuthorMailableAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);
    }

    public void Dispose() => _meters.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private RetentionPass Pass()
    {
        var metrics = new MainMetrics(_meters);
        var fanOut = new ChipFanOut(Mock.Of<IChipMatchQueries>(), _outbox.Object, Mock.Of<IAiSignals>(), Options.Create(new ChipMatchingOptions()), metrics, new FakeLogger<ChipFanOut>());
        var deletion = new ListingDeletion(_lifecycle.Object, _outbox.Object, fanOut);
        return new RetentionPass(_store.Object, _unitOfWork.Object, _listings.Object, _mails, _mailSignal.Object, deletion, _stateSignal.Object, _purge.Object, Options.Create(_options), _time, metrics, _logger);
    }

    private Listing Closed(int n, DateTimeOffset? closedAt = null, bool warned = false, DateTimeOffset? sentAt = null)
    {
        var id = new Guid($"00000000-0000-0000-0000-{n:D12}");
        var listing = Listing.Create(ListingBuilder.New() with { Id = id }, ListingBuilder.Now);
        listing.Close(CloseReason.Reunited, closedAt ?? _closedAt);
        if (warned)
        {
            listing.MarkRetentionNotice(sentAt ?? _due.AddDays(-8));
        }

        _stored[id] = listing;
        return listing;
    }

    private void DueIs(params Listing[] listings) =>
        _store.Setup(s => s.GetDueListingIdsAsync(It.IsAny<DateTimeOffset>(), It.IsAny<int>(), It.IsAny<CancellationToken>())).ReturnsAsync([.. listings.Select(l => l.Id)]);

    // ---- deleting what is due ----

    [Fact]
    [Trait("AC", "FEAT-028/US-2/S1")]
    public async Task DueAndWarned_IsSoftDeletedThroughTheSharedCore_AndThePurgeRunsAfterIt()
    {
        var listing = Closed(1, warned: true);
        DueIs(listing);
        using var counter = new MetricCollector<long>(_meters, MainMetrics.MeterName, "main.retention.deleted");

        var result = await Pass().RunAsync(Ct);

        result.Deleted.ShouldBe(1);
        listing.IsDeleted.ShouldBeTrue();
        listing.DeletedAt.ShouldBe(_due);
        _lifecycle.Verify(l => l.OnListingLeftActiveAsync(listing.Id, _due, true, It.IsAny<CancellationToken>()), Times.Once);
        _outbox.Verify(o => o.AddListingStateChanged(listing.Id, _due), Times.Once);
        _lifecycle.Verify(l => l.Committed(It.IsAny<ContactLifecycleOutcome>()), Times.Once);
        _stateSignal.Verify(s => s.Notify(), Times.Once);
        _purge.Verify(p => p.RunAsync(It.IsAny<CancellationToken>()), Times.Once);
        counter.GetMeasurementSnapshot().Single().Tags["path"].ShouldBe("notice");
        _logger.Collector.GetSnapshot().Single(r => r.Id.Id == 8844).Message.ShouldBe($"Listing {listing.Id} deleted by the retention rule (Notice).");
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-2/S1")]
    public async Task TheExactDueInstant_IsDeletable_OneTickBeforeIsNot()
    {
        var onTime = Closed(1, warned: true);
        var early = Closed(2, closedAt: _closedAt.AddTicks(1), warned: true, sentAt: _due.AddDays(-8));
        early.Reopen(_due.AddDays(-1));
        early.Close(CloseReason.Other, _closedAt.AddTicks(1));
        typeof(Listing).GetProperty(nameof(Listing.RetentionDueAt))!.SetValue(early, _due.AddTicks(1));
        DueIs(onTime, early);

        var result = await Pass().RunAsync(Ct);

        result.Deleted.ShouldBe(1);
        onTime.IsDeleted.ShouldBeTrue();
        early.IsDeleted.ShouldBeFalse("the date is checked again inside the deleting transaction: never early");
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-3/S1")]
    public async Task MailableAuthorWithoutTheNotice_IsNeverDeleted_EvenWhenTheStoreOffersIt()
    {
        var listing = Closed(1, warned: false);
        DueIs(listing);

        var result = await Pass().RunAsync(Ct);

        result.Deleted.ShouldBe(0);
        listing.IsDeleted.ShouldBeFalse();
        _lifecycle.Verify(l => l.OnListingLeftActiveAsync(It.IsAny<Guid>(), It.IsAny<DateTimeOffset>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-3/S3")]
    public async Task UnverifiedAuthor_IsDeletedOnTheDueDate_WithoutAnyMail()
    {
        var listing = Closed(1, warned: false);
        _store.Setup(s => s.IsAuthorMailableAsync(listing.AuthorId, It.IsAny<CancellationToken>())).ReturnsAsync(false);
        DueIs(listing);
        using var counter = new MetricCollector<long>(_meters, MainMetrics.MeterName, "main.retention.deleted");

        var result = await Pass().RunAsync(Ct);

        result.Deleted.ShouldBe(1);
        listing.IsDeleted.ShouldBeTrue();
        _mails.RetentionWarnings.ShouldBeEmpty();
        counter.GetMeasurementSnapshot().Single().Tags["path"].ShouldBe("unverified");
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-2/S3")]
    public async Task ReopenedBetweenTheListAndTheDelete_Wins_NothingIsDeleted()
    {
        var listing = Closed(1, warned: true);
        DueIs(listing);
        listing.Reopen(_due.AddMinutes(-1));

        var result = await Pass().RunAsync(Ct);

        result.Deleted.ShouldBe(0);
        listing.IsDeleted.ShouldBeFalse();
        listing.Status.ShouldBe(ListingStatus.Active);
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-2/S4")]
    public async Task ActiveAndRemovedListings_AreNeverDeleted_RemovedIsSuspended()
    {
        var active = Listing.Create(ListingBuilder.New() with { Id = new Guid("00000000-0000-0000-0000-000000000010") }, ListingBuilder.Now);
        _stored[active.Id] = active;
        var removed = Closed(11, warned: true);
        removed.Remove("Spam", _due.AddDays(-30));
        DueIs(active, removed);

        var result = await Pass().RunAsync(Ct);

        result.Deleted.ShouldBe(0);
        active.IsDeleted.ShouldBeFalse();
        removed.IsDeleted.ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-2/S6")]
    public async Task TheSecondRunOfTheDay_FindsNothingLeft()
    {
        var listing = Closed(1, warned: true);
        var calls = 0;
        _store.Setup(s => s.GetDueListingIdsAsync(It.IsAny<DateTimeOffset>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .Returns(() => Task.FromResult<IReadOnlyList<Guid>>(calls++ == 0 ? [listing.Id] : []));

        var first = await Pass().RunAsync(Ct);
        var second = await Pass().RunAsync(Ct);

        first.Deleted.ShouldBe(1);
        second.Deleted.ShouldBe(0);
        _lifecycle.Verify(l => l.OnListingLeftActiveAsync(It.IsAny<Guid>(), It.IsAny<DateTimeOffset>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-2/S6")]
    public async Task OneFailingDelete_IsLoggedByIdAndType_AndTheOthersStillGo()
    {
        var bad = Closed(1, warned: true);
        var good = Closed(2, warned: true);
        DueIs(bad, good);
        _lifecycle.Setup(l => l.OnListingLeftActiveAsync(bad.Id, It.IsAny<DateTimeOffset>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new TimeoutException("Server=tcp:secret"));

        var result = await Pass().RunAsync(Ct);

        result.Failed.ShouldBe(1);
        result.Deleted.ShouldBe(1);
        var record = _logger.Collector.GetSnapshot().Single(r => r.Id.Id == 8851);
        record.Message.ShouldBe($"Retention delete of listing {bad.Id} failed (TimeoutException).");
        record.Message.ShouldNotContain("secret");
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-2/S6")]
    public async Task ConcurrentChange_SkipsTheListing_NoErrorCounted()
    {
        var listing = Closed(1, warned: true);
        DueIs(listing);
        _unitOfWork.Setup(u => u.SaveChangesAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new ListingConcurrencyException());

        var result = await Pass().RunAsync(Ct);

        result.Failed.ShouldBe(0);
        result.Deleted.ShouldBe(0);
    }

    [Fact]
    [Trait("AC", "FEAT-028/NFR-Performance")]
    public async Task ADatabaseFailureInTheRetentionPhases_NeverStopsThePurge()
    {
        _store.Setup(s => s.GetClosedWithoutDateAsync(It.IsAny<int>(), It.IsAny<CancellationToken>())).ThrowsAsync(new TimeoutException("secret"));
        _store.Setup(s => s.GetAuthorsToWarnAsync(It.IsAny<DateTimeOffset>(), It.IsAny<int>(), It.IsAny<CancellationToken>())).ThrowsAsync(new TimeoutException("secret"));
        _store.Setup(s => s.GetDueListingIdsAsync(It.IsAny<DateTimeOffset>(), It.IsAny<int>(), It.IsAny<CancellationToken>())).ThrowsAsync(new TimeoutException("secret"));

        await Pass().RunAsync(Ct);

        _purge.Verify(p => p.RunAsync(It.IsAny<CancellationToken>()), Times.Once);
        _logger.Collector.GetSnapshot().Where(r => r.Id.Id == 8401).ShouldAllBe(r => !r.Message.Contains("secret", StringComparison.Ordinal));
    }

    [Fact]
    [Trait("AC", "FEAT-028/NFR-Performance")]
    public async Task TheDeleteCap_IsPassedToTheStore_AndTheTimeBudgetStopsTheLoop()
    {
        _options.MaxPurgesPerPass = 3;
        _options.MaxPassDuration = TimeSpan.FromSeconds(10);
        var listings = new[] { Closed(1, warned: true), Closed(2, warned: true), Closed(3, warned: true) };
        DueIs(listings);
        _lifecycle.Setup(l => l.OnListingLeftActiveAsync(It.IsAny<Guid>(), It.IsAny<DateTimeOffset>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                _time.Advance(TimeSpan.FromSeconds(6));
                return Task.FromResult(default(ContactLifecycleOutcome));
            });

        var result = await Pass().RunAsync(Ct);

        _store.Verify(s => s.GetDueListingIdsAsync(It.IsAny<DateTimeOffset>(), 3, It.IsAny<CancellationToken>()), Times.Once);
        result.Deleted.ShouldBe(2);
        _logger.Collector.GetSnapshot().ShouldContain(r => r.Id.Id == 8847);
    }

    // ---- dating legacy listings ----

    [Fact]
    [Trait("AC", "FEAT-028/US-5/S2")]
    public async Task LegacyClosedListing_GetsTheFloor_NotAnInstantDeletion()
    {
        var legacy = Closed(1, closedAt: _due.AddMonths(-9));
        typeof(Listing).GetProperty(nameof(Listing.RetentionDueAt))!.SetValue(legacy, null);
        _store.Setup(s => s.GetClosedWithoutDateAsync(It.IsAny<int>(), It.IsAny<CancellationToken>())).ReturnsAsync([legacy]);

        var result = await Pass().RunAsync(Ct);

        result.DatesInitialised.ShouldBe(1);
        legacy.RetentionDueAt.ShouldBe(_due.AddDays(30));
        legacy.IsDeleted.ShouldBeFalse();
        _logger.Collector.GetSnapshot().Single(r => r.Id.Id == 8845).Message.ShouldBe("1 Closed listings got a retention date.");
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-5/S2")]
    public async Task LegacyDate_KeepsTheOriginalWhenItIsFurtherAwayThanTheFloor()
    {
        var recent = Closed(1, closedAt: _due.AddDays(-10));
        typeof(Listing).GetProperty(nameof(Listing.RetentionDueAt))!.SetValue(recent, null);
        _store.Setup(s => s.GetClosedWithoutDateAsync(It.IsAny<int>(), It.IsAny<CancellationToken>())).ReturnsAsync([recent]);

        await Pass().RunAsync(Ct);

        recent.RetentionDueAt.ShouldBe(_due.AddDays(-10).AddMonths(6));
    }

    [Fact]
    public async Task NothingToDate_SavesNothing()
    {
        var result = await Pass().RunAsync(Ct);

        result.DatesInitialised.ShouldBe(0);
        _unitOfWork.Verify(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    // ---- warnings ----

    [Fact]
    [Trait("AC", "FEAT-028/US-3/S1")]
    public async Task EveryAuthorInTheWindow_GetsOneWarningRow_TheDispatcherIsWoken_AndTheLogHasIdsOnly()
    {
        var first = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001");
        var second = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000002");
        _store.Setup(s => s.GetAuthorsToWarnAsync(_due, 200, It.IsAny<CancellationToken>())).ReturnsAsync([new AuthorToWarn(first, 1), new AuthorToWarn(second, 5)]);
        using var counter = new MetricCollector<long>(_meters, MainMetrics.MeterName, "main.retention.warnings_queued");

        var result = await Pass().RunAsync(Ct);

        result.Warned.ShouldBe(2);
        _mails.RetentionWarnings.ShouldBe([first, second]);
        _mailSignal.Verify(s => s.Notify(), Times.Once);
        counter.GetMeasurementSnapshot().Sum(m => m.Value).ShouldBe(2);
        _logger.Collector.GetSnapshot().Single(r => r.Id.Id == 8842 && r.Message.Contains("5 listings", StringComparison.Ordinal)).Message.ShouldBe($"Retention warning queued for author {second}: 5 listings.");
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-3/S6")]
    public async Task AWarningThatAlreadyWaits_IsASilentNoOp()
    {
        var author = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001");
        _store.Setup(s => s.GetAuthorsToWarnAsync(It.IsAny<DateTimeOffset>(), It.IsAny<int>(), It.IsAny<CancellationToken>())).ReturnsAsync([new AuthorToWarn(author, 1)]);
        _unitOfWork.Setup(u => u.SaveChangesAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new UniqueConstraintViolationException());

        var result = await Pass().RunAsync(Ct);

        result.Warned.ShouldBe(0);
        _mailSignal.Verify(s => s.Notify(), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-028/NFR-Performance")]
    public async Task TheWarningCap_IsPassedToTheStore()
    {
        _options.MaxWarningsQueuedPerPass = 7;

        await Pass().RunAsync(Ct);

        _store.Verify(s => s.GetAuthorsToWarnAsync(It.IsAny<DateTimeOffset>(), 7, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-028/NFR-Observability")]
    public async Task TheBacklogGauges_FollowTheOldestOverdueDate()
    {
        _store.Setup(s => s.GetDueBacklogAsync(It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).ReturnsAsync(new RetentionBacklog(3, _due.AddHours(-5)));
        using var due = new MetricCollector<int>(_meters, MainMetrics.MeterName, "main.retention.due");
        using var age = new MetricCollector<long>(_meters, MainMetrics.MeterName, "main.retention.overdue_oldest_age");

        await Pass().RunAsync(Ct);
        due.RecordObservableInstruments();
        age.RecordObservableInstruments();

        due.GetMeasurementSnapshot()[^1].Value.ShouldBe(3);
        age.GetMeasurementSnapshot()[^1].Value.ShouldBe(5 * 3600);
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-2/S7")]
    public async Task Cancelled_Throws_AndNothingIsDeleted()
    {
        var listing = Closed(1, warned: true);
        DueIs(listing);
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        await Should.ThrowAsync<OperationCanceledException>(() => Pass().RunAsync(cancelled.Token));

        listing.IsDeleted.ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-3/S3")]
    public async Task VerifiedFlagFlipsAfterTheWarningWasQueued_TheAuthorIsUnmailable_TheDateAloneDecides()
    {
        var listing = Closed(1, warned: false);
        var author = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000009");
        _store.Setup(s => s.GetAuthorsToWarnAsync(It.IsAny<DateTimeOffset>(), It.IsAny<int>(), It.IsAny<CancellationToken>())).ReturnsAsync([new AuthorToWarn(author, 1)]);
        _store.Setup(s => s.IsAuthorMailableAsync(listing.AuthorId, It.IsAny<CancellationToken>())).ReturnsAsync(false);
        DueIs(listing);

        var onTheDate = await Pass().RunAsync(Ct);

        onTheDate.Warned.ShouldBe(1, "queued while the snapshot said verified");
        onTheDate.Deleted.ShouldBe(1, "no notice will ever be stamped (the dispatcher drops the row as unverified), so the date decides");
        listing.IsDeleted.ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-3/S3")]
    public async Task UnmailableAuthor_IsNotDeletedBeforeTheDate()
    {
        var listing = Closed(1, warned: false);
        typeof(Listing).GetProperty(nameof(Listing.RetentionDueAt))!.SetValue(listing, _due.AddTicks(1));
        _store.Setup(s => s.IsAuthorMailableAsync(listing.AuthorId, It.IsAny<CancellationToken>())).ReturnsAsync(false);
        DueIs(listing);

        var result = await Pass().RunAsync(Ct);

        result.Deleted.ShouldBe(0);
        listing.IsDeleted.ShouldBeFalse();
    }
}
