using Main.Application.Abstractions;
using Main.Application.Email;
using Main.Application.Erasure;
using Main.Application.Listings.ChipMatching;
using Main.Application.Results;
using Main.Domain.Listings;
using Main.UnitTests.TestSupport;
using Microsoft.Extensions.Diagnostics.Metrics.Testing;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace Main.UnitTests.Application;

/// <summary>The account erasure of Main (FEAT-010 US-2): order of the steps, one transaction under the user lock, idempotency, partial Blob failure.</summary>
public sealed class EraseUserHandlerTests : IDisposable
{
    private static readonly Guid _user = Guid.Parse("aaaaaaaa-0000-0000-0000-0000000000aa");
    private static readonly Guid _listing1 = Guid.Parse("11111111-0000-0000-0000-000000000001");
    private static readonly Guid _listing2 = Guid.Parse("11111111-0000-0000-0000-000000000002");

    private readonly Mock<IUserErasureStore> _store = new(MockBehavior.Strict);
    private readonly Mock<IUnitOfWork> _unitOfWork = new(MockBehavior.Strict);
    private readonly Mock<IOutbox> _outbox = new(MockBehavior.Strict);
    private readonly Mock<IPhotoFolderErasureSignal> _signal = new(MockBehavior.Strict);
    private readonly Mock<IListingStateSignal> _listingStateSignal = new();
    private readonly Mock<IEmailDispatchSignal> _emailSignal = new(MockBehavior.Strict);
    private readonly Mock<IChipMatchQueries> _chipQueries = new();
    private readonly Mock<IAiSignals> _aiSignals = new();
    private readonly FakeTimeProvider _time = new(ListingBuilder.Now);
    private readonly TestMeterFactory _meters = new();
    private readonly FakeLogger<EraseUserHandler> _logger = new();
    private readonly List<string> _journal = [];
    private int _commits;
    private int _runs;

    public void Dispose() => _meters.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private Main.Application.Observability.MainMetrics? _metrics;

    private Main.Application.Observability.MainMetrics Metrics => _metrics ??= new Main.Application.Observability.MainMetrics(_meters);

    private EraseUserHandler Handler() => new(
        _store.Object,
        _unitOfWork.Object,
        _outbox.Object,
        _signal.Object,
        _listingStateSignal.Object,
        _emailSignal.Object,
        new ChipFanOut(
            _chipQueries.Object,
            _outbox.Object,
            _aiSignals.Object,
            Microsoft.Extensions.Options.Options.Create(new ChipMatchingOptions()),
            Metrics,
            new FakeLogger<ChipFanOut>()),
        _time,
        Metrics,
        _logger);

    private void SetupTransaction(bool lockGranted = true, int runs = 1)
    {
        _unitOfWork.Setup(u => u.RunAsync(It.IsAny<Func<CancellationToken, Task<bool>>>(), It.IsAny<CancellationToken>()))
            .Returns<Func<CancellationToken, Task<bool>>, CancellationToken>(async (operation, token) =>
            {
                for (var attempt = 0; attempt < runs; attempt++)
                {
                    _runs++;
                    _journal.Clear();
                    if (await operation(token))
                    {
                        _commits++;
                    }
                }
            });
        _unitOfWork.Setup(u => u.AcquireUserQuotaLockAsync(_user, It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                _journal.Add("lock");
                return Task.FromResult(lockGranted);
            });
        _unitOfWork.Setup(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                _journal.Add("save");
                return Task.CompletedTask;
            });
    }

    private void SetupStore(params Guid[] listingIds) => SetupStore(listingIds, requesters: [], requestsDeleted: 0, pendingMailsDeleted: 0);

    private void SetupStore(Guid[] listingIds, Guid[] requesters, int requestsDeleted, int pendingMailsDeleted, ErasedChipListing[]? chipListings = null)
    {
        chipListings ??= [];
        SetupStoreCore(listingIds, requesters, requestsDeleted, pendingMailsDeleted, chipListings);
    }

    private void SetupStoreCore(Guid[] listingIds, Guid[] requesters, int requestsDeleted, int pendingMailsDeleted, ErasedChipListing[] chipListings)
    {
        _store.Setup(s => s.GetRequestersOfOpenRequestsAsync(_user, It.IsAny<CancellationToken>())).Returns(() =>
        {
            _journal.Add("open-requesters");
            return Task.FromResult<IReadOnlyList<Guid>>(requesters);
        });
        _store.Setup(s => s.DeleteContactRequestsAsync(_user, It.IsAny<CancellationToken>())).Returns(() => Count("contact-requests", requestsDeleted));
        _store.Setup(s => s.DeletePendingEmailsAsync(_user, It.IsAny<CancellationToken>())).Returns(() => Count("pending-mails", pendingMailsDeleted));
        _store.Setup(s => s.QueueNeutralNotAcceptedAsync(It.IsAny<IReadOnlyCollection<Guid>>(), ListingBuilder.Now, It.IsAny<CancellationToken>()))
            .Returns<IReadOnlyCollection<Guid>, DateTimeOffset, CancellationToken>((ids, _, _) => Count("neutral-mails", ids.Count));
        _store.Setup(s => s.UpsertErasedAuthorAsync(_user, ListingBuilder.Now, It.IsAny<CancellationToken>())).Returns(() => Step("author"));
        _store.Setup(s => s.GetListingIdsAsync(_user, It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                _journal.Add("ids");
                return Task.FromResult<IReadOnlyList<Guid>>(listingIds);
            });
        _store.Setup(s => s.GetActiveChipListingsAsync(_user, It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                _journal.Add("chip-listings");
                return Task.FromResult<IReadOnlyList<ErasedChipListing>>(chipListings);
            });
        _store.Setup(s => s.DeleteMatchDataAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>())).Returns(() => Count("match-data", 0));
        _store.Setup(s => s.DeleteReportsOfAuthorListingsAsync(_user, It.IsAny<CancellationToken>())).Returns(() => Count("reports", 0));
        _store.Setup(s => s.DeleteListingStateMessagesAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>())).Returns(() => Count("outbox-photo", 0));
        _store.Setup(s => s.DeleteListingsAsync(_user, It.IsAny<CancellationToken>())).Returns(() => Count("listings", listingIds.Length));
        _store.Setup(s => s.NullReporterCommentsAsync(_user, It.IsAny<CancellationToken>())).Returns(() => Step("comments"));
        _store.Setup(s => s.NullActorEmailsAsync(_user, It.IsAny<CancellationToken>())).Returns(() => Step("actor-emails"));
        _store.Setup(s => s.AddFolderErasuresAsync(It.IsAny<IReadOnlyCollection<Guid>>(), ListingBuilder.Now, It.IsAny<CancellationToken>())).Returns(() => Step("folders"));
        _outbox.Setup(o => o.AddListingErased(It.IsAny<Guid>(), ListingBuilder.Now)).Callback<Guid, DateTimeOffset>((id, _) => _journal.Add($"erased:{id:N}"));
    }

    private Task Step(string name)
    {
        _journal.Add(name);
        return Task.CompletedTask;
    }

    private Task<int> Count(string name, int rows)
    {
        _journal.Add(name);
        return Task.FromResult(rows);
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-2/S1")]
    [Trait("AC", "FEAT-010/US-2/S3")]
    public async Task Erase_RunsEveryStepInOrderInOneTransactionUnderTheUserLock()
    {
        SetupTransaction();
        SetupStore(_listing1, _listing2);
        _signal.Setup(s => s.Notify());

        var result = await Handler().HandleAsync(_user, Ct);

        result.Status.ShouldBe(ResultStatus.Ok);
        result.Value.ShouldBe(new EraseUserResult(2, 2));
        _journal.ShouldBe(
            [
                "lock", "author", "ids", "open-requesters", "contact-requests", "pending-mails", "neutral-mails", "chip-listings", "reports", "outbox-photo", "match-data", "listings", "comments", "actor-emails", "folders",
                $"erased:{_listing1:N}", $"erased:{_listing2:N}", "save",
            ],
            "contact requests and their mails go first, then reports before listings (NO ACTION keys); the lock is first; one save at the end");
        _commits.ShouldBe(1);
        _runs.ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-2/S1")]
    public async Task Erase_PassesTheListingIdsToTheOutboxCleanupAndTheFolderRows()
    {
        SetupTransaction();
        SetupStore(_listing1, _listing2);
        _signal.Setup(s => s.Notify());

        await Handler().HandleAsync(_user, Ct);

        _store.Verify(s => s.DeleteListingStateMessagesAsync(It.Is<IReadOnlyCollection<Guid>>(ids => ids.SequenceEqual(new[] { _listing1, _listing2 })), It.IsAny<CancellationToken>()), Times.Once);
        _store.Verify(s => s.AddFolderErasuresAsync(It.Is<IReadOnlyCollection<Guid>>(ids => ids.SequenceEqual(new[] { _listing1, _listing2 })), ListingBuilder.Now, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-11/S1")]
    public async Task Erase_DeletesTheMatchDataOfEveryErasedListing()
    {
        SetupTransaction();
        SetupStore(_listing1, _listing2);
        _signal.Setup(s => s.Notify());

        await Handler().HandleAsync(_user, Ct);

        _store.Verify(s => s.DeleteMatchDataAsync(It.Is<IReadOnlyCollection<Guid>>(ids => ids.SequenceEqual(new[] { _listing1, _listing2 })), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-11/S2")]
    public async Task Erase_ActiveChipListing_RunsTheFanOutForItsCounterparts_BeforeTheListingIsDeleted()
    {
        var counterpart = Guid.Parse("cccccccc-0000-0000-0000-000000000001");
        SetupTransaction();
        SetupStore([_listing1], [], 0, 0, [new ErasedChipListing(_listing1, ListingType.Lost, "981020000123456")]);
        _signal.Setup(s => s.Notify());
        _chipQueries.Setup(q => q.GetFanOutIdsAsync("981020000123456", ListingType.Found, _user, It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([counterpart]);
        _outbox.Setup(o => o.AddListingStateChanged(counterpart, ListingBuilder.Now)).Callback<Guid, DateTimeOffset>((id, _) => _journal.Add($"republish:{id:N}"));
        _aiSignals.Setup(a => a.BumpAsync(counterpart, ListingBuilder.Now, It.IsAny<CancellationToken>())).Returns(() => Step("bump"));

        await Handler().HandleAsync(_user, Ct);

        var order = _journal.ToList();
        order.IndexOf($"republish:{counterpart:N}").ShouldBeGreaterThan(order.IndexOf("chip-listings"));
        order.IndexOf($"republish:{counterpart:N}").ShouldBeLessThan(order.IndexOf("listings"));
        order.ShouldContain("bump");
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-11/S3")]
    public async Task Erase_WithoutChipListings_RunsNoFanOutQuery()
    {
        SetupTransaction();
        SetupStore(_listing1);
        _signal.Setup(s => s.Notify());

        await Handler().HandleAsync(_user, Ct);

        _chipQueries.Verify(q => q.GetFanOutIdsAsync(It.IsAny<string>(), It.IsAny<ListingType>(), It.IsAny<Guid>(), It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-2/S2")]
    public async Task Erase_SignalsTheRetrierOnlyAfterTheCommit_AndNeverDeletesBlobsInline()
    {
        SetupTransaction();
        SetupStore(_listing1);
        var commitsWhenSignalled = -1;
        _signal.Setup(s => s.Notify()).Callback(() => commitsWhenSignalled = _commits);

        await Handler().HandleAsync(_user, Ct);

        commitsWhenSignalled.ShouldBe(1);
        _signal.Verify(s => s.Notify(), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-2/S2")]
    public async Task Erase_ReportsEveryFolderAsPending_BecauseTheRetrierDeletesThemAsynchronously()
    {
        SetupTransaction();
        SetupStore(_listing1, _listing2);
        _signal.Setup(s => s.Notify());

        var result = await Handler().HandleAsync(_user, Ct);

        result.Status.ShouldBe(ResultStatus.Ok);
        result.Value.ShouldBe(new EraseUserResult(2, 2));
        _signal.Verify(s => s.Notify(), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-026/US-1/S1")]
    public async Task Erase_SignalsTheListingStateDispatcherOnceAfterTheCommit()
    {
        SetupTransaction();
        SetupStore(_listing1, _listing2);
        _signal.Setup(s => s.Notify());
        var commitsWhenSignalled = -1;
        _listingStateSignal.Setup(s => s.Notify()).Callback(() => commitsWhenSignalled = _commits);

        await Handler().HandleAsync(_user, Ct);

        commitsWhenSignalled.ShouldBe(1);
        _listingStateSignal.Verify(s => s.Notify(), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-026/US-1/S5")]
    public async Task Erase_WithNothingToErase_DoesNotSignalTheListingStateDispatcher()
    {
        SetupTransaction();
        SetupStore();

        await Handler().HandleAsync(_user, Ct);

        _listingStateSignal.Verify(s => s.Notify(), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-026/US-4/S1")]
    public async Task Erase_LockNotGranted_DoesNotSignalTheListingStateDispatcher()
    {
        SetupTransaction(lockGranted: false);

        await Handler().HandleAsync(_user, Ct);

        _listingStateSignal.Verify(s => s.Notify(), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-2/S2")]
    public async Task Erase_WithNothingToErase_DoesNotSignalTheRetrier()
    {
        SetupTransaction();
        SetupStore();

        await Handler().HandleAsync(_user, Ct);

        _signal.Verify(s => s.Notify(), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-2/S1")]
    public async Task Erase_AgainForTheSameUser_FindsNothingAndAnswersZeros()
    {
        SetupTransaction();
        SetupStore();

        var result = await Handler().HandleAsync(_user, Ct);

        result.Status.ShouldBe(ResultStatus.Ok);
        result.Value.ShouldBe(new EraseUserResult(0, 0));
        _signal.VerifyNoOtherCalls();
        _outbox.Verify(o => o.AddListingErased(It.IsAny<Guid>(), It.IsAny<DateTimeOffset>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-2/S1")]
    public async Task Erase_LockNotGranted_Is409TryAgain_AndNothingIsChanged()
    {
        SetupTransaction(lockGranted: false);

        var result = await Handler().HandleAsync(_user, Ct);

        result.Status.ShouldBe(ResultStatus.Conflict);
        result.Code.ShouldBe("try-again");
        _commits.ShouldBe(0);
        _store.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-2/S2")]
    public async Task Erase_DatabaseFailure_Is503_NoBlobIsTouched_AndTheLogHasNoMessage()
    {
        SetupTransaction();
        SetupStore(_listing1);
        _store.Setup(s => s.DeleteListingsAsync(_user, It.IsAny<CancellationToken>())).ThrowsAsync(new TimeoutException("server.database.windows.net secret"));

        var result = await Handler().HandleAsync(_user, Ct);

        result.Status.ShouldBe(ResultStatus.Unavailable);
        result.Code.ShouldBe("database-unavailable");
        _logger.Collector.GetSnapshot().Single(r => r.Id.Id == 8401).Message.ShouldNotContain("windows.net");
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-2/S1")]
    public async Task Erase_WhenTheTransactionRunsAgainAfterATransientFault_StartsFromNothing()
    {
        SetupTransaction(runs: 2);
        SetupStore(_listing1);
        _signal.Setup(s => s.Notify());

        var result = await Handler().HandleAsync(_user, Ct);

        result.Value.ShouldBe(new EraseUserResult(1, 1));
        _runs.ShouldBe(2);
    }

    [Fact]
    public async Task Erase_EmptyUserId_IsInvalidAndNothingIsCalled()
    {
        var result = await Handler().HandleAsync(Guid.Empty, Ct);

        result.Status.ShouldBe(ResultStatus.Invalid);
        _unitOfWork.VerifyNoOtherCalls();
        _store.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Erase_Cancelled_IsNotSwallowed()
    {
        SetupTransaction();
        _unitOfWork.Setup(u => u.RunAsync(It.IsAny<Func<CancellationToken, Task<bool>>>(), It.IsAny<CancellationToken>())).ThrowsAsync(new OperationCanceledException());

        await Should.ThrowAsync<OperationCanceledException>(() => Handler().HandleAsync(_user, Ct));
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-2/S1")]
    public async Task Erase_CountsTheUserAndLogsOnlyIdsAndCounts()
    {
        SetupTransaction();
        SetupStore(_listing1);
        _signal.Setup(s => s.Notify());
        using var collector = new MetricCollector<long>(_meters, "AIAnimalFind.Main", "main.erasure.users");

        await Handler().HandleAsync(_user, Ct);

        collector.GetMeasurementSnapshot().ShouldHaveSingleItem().Value.ShouldBe(1);
        var log = _logger.Collector.GetSnapshot().Single(r => r.Id.Id == 8701);
        log.Message.ShouldBe($"User {_user} erased: 1 listings, 1 photo folders still pending.");
    }

    [Fact]
    public void Gauge_ReportsTheLastPendingCountSetByTheRetrier()
    {
        var metrics = Metrics;
        using var gauge = new MetricCollector<int>(_meters, "AIAnimalFind.Main", "main.erasure.photo_folders.pending");

        metrics.SetPhotoFoldersPending(3);
        gauge.RecordObservableInstruments();

        gauge.LastMeasurement!.Value.ShouldBe(3);
    }

    [Fact]
    public async Task Erase_NoDispatchedOrEmailLeaksIntoTheOutboxCall()
    {
        SetupTransaction();
        SetupStore(_listing1);
        _signal.Setup(s => s.Notify());

        await Handler().HandleAsync(_user, Ct);

        _outbox.Verify(o => o.AddListingErased(_listing1, ListingBuilder.Now), Times.Once);
        _outbox.VerifyNoOtherCalls();
    }

    // ---- FEAT-011: contact requests and queued e-mails ----

    private static readonly Guid _requesterA = Guid.Parse("aaaaaaaa-0000-0000-0000-0000000000b1");
    private static readonly Guid _requesterB = Guid.Parse("aaaaaaaa-0000-0000-0000-0000000000b2");

    [Fact]
    [Trait("AC", "FEAT-011/US-4")]
    public async Task Erase_DeletesContactRequestsAndPendingMailsBeforeTheListings_AndQueuesTheNeutralMailsAfterThem()
    {
        SetupTransaction();
        SetupStore([_listing1], [_requesterA], requestsDeleted: 3, pendingMailsDeleted: 2);
        _signal.Setup(s => s.Notify());
        _emailSignal.Setup(s => s.Notify());

        var result = await Handler().HandleAsync(_user, Ct);

        result.Value.ShouldBe(new EraseUserResult(1, 1, 3));
        var steps = _journal;
        steps.IndexOf("open-requesters").ShouldBeLessThan(steps.IndexOf("contact-requests"));
        steps.IndexOf("contact-requests").ShouldBeLessThan(steps.IndexOf("pending-mails"));
        steps.IndexOf("pending-mails").ShouldBeLessThan(steps.IndexOf("neutral-mails"), "the neutral mails must not be removed by the delete of the user's own mails");
        steps.IndexOf("neutral-mails").ShouldBeLessThan(steps.IndexOf("listings"));
        steps.IndexOf("contact-requests").ShouldBeLessThan(steps.IndexOf("reports"));
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-4")]
    public async Task Erase_ThePeopleWhoseOpenRequestsAskedTheUser_GetTheNeutralMail_AndTheDispatcherIsWokenAfterTheCommit()
    {
        SetupTransaction();
        SetupStore([_listing1], [_requesterA, _requesterB], requestsDeleted: 2, pendingMailsDeleted: 0);
        _signal.Setup(s => s.Notify());
        var commitsWhenWoken = -1;
        _emailSignal.Setup(s => s.Notify()).Callback(() => commitsWhenWoken = _commits);

        await Handler().HandleAsync(_user, Ct);

        _store.Verify(
            s => s.QueueNeutralNotAcceptedAsync(It.Is<IReadOnlyCollection<Guid>>(ids => ids.SequenceEqual(new[] { _requesterA, _requesterB })), ListingBuilder.Now, It.IsAny<CancellationToken>()),
            Times.Once);
        commitsWhenWoken.ShouldBe(1);
        _emailSignal.Verify(s => s.Notify(), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-4")]
    public async Task Erase_WhenTheUserOnlyRequested_NoOneIsMailed_AndTheDispatcherIsNotWoken()
    {
        SetupTransaction();
        SetupStore([_listing1], [], requestsDeleted: 4, pendingMailsDeleted: 1);
        _signal.Setup(s => s.Notify());

        var result = await Handler().HandleAsync(_user, Ct);

        result.Value.ContactRequestsDeleted.ShouldBe(4);
        _emailSignal.Verify(s => s.Notify(), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-4")]
    public async Task Erase_AgainWithNothingLeft_IsTheSameQuietResult_AndMailsNobody()
    {
        SetupTransaction();
        SetupStore();

        var first = await Handler().HandleAsync(_user, Ct);
        var second = await Handler().HandleAsync(_user, Ct);

        first.Value.ShouldBe(new EraseUserResult(0, 0, 0));
        second.Value.ShouldBe(first.Value);
        _emailSignal.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-4")]
    public async Task Erase_WhenTheContactStepFails_RollsBack_AndAnswers503()
    {
        SetupTransaction();
        SetupStore([_listing1], [], 0, 0);
        _store.Setup(s => s.DeleteContactRequestsAsync(_user, It.IsAny<CancellationToken>())).ThrowsAsync(new TimeoutException("server.database.windows.net"));

        var result = await Handler().HandleAsync(_user, Ct);

        result.Status.ShouldBe(ResultStatus.Unavailable);
        _commits.ShouldBe(0);
        _store.Verify(s => s.DeleteListingsAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
        _emailSignal.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-011/NFR-privacy")]
    public async Task Erase_LogsTheContactCountsOnly()
    {
        SetupTransaction();
        SetupStore([_listing1], [_requesterA], requestsDeleted: 2, pendingMailsDeleted: 1);
        _signal.Setup(s => s.Notify());
        _emailSignal.Setup(s => s.Notify());

        await Handler().HandleAsync(_user, Ct);

        var log = _logger.Collector.GetSnapshot().Single(r => r.Id.Id == 8818);
        log.Message.ShouldBe($"User {_user} erased: 2 contact requests, 1 pending e-mails removed, 1 neutral e-mails queued.");
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-4")]
    public async Task Erase_QueuesTheNeutralMailForEveryRequesterTheStoreReports_OpenOrWithAnUnsentNotice_OncePerRequester()
    {
        // The store reports requesters of open requests and of ended ones whose not-accepted mail is unsent (distinct); the handler mails each once.
        SetupTransaction();
        SetupStore([_listing1], [_requesterA, _requesterB], requestsDeleted: 3, pendingMailsDeleted: 1);
        _signal.Setup(s => s.Notify());
        _emailSignal.Setup(s => s.Notify());

        await Handler().HandleAsync(_user, Ct);
        var second = await Handler().HandleAsync(_user, Ct);

        _store.Verify(s => s.QueueNeutralNotAcceptedAsync(It.Is<IReadOnlyCollection<Guid>>(ids => ids.Count == 2), ListingBuilder.Now, It.IsAny<CancellationToken>()), Times.Exactly(2));
        second.Status.ShouldBe(ResultStatus.Ok);
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-4")]
    public async Task Erase_ASecondCallAfterTheDelete_FindsNoRequestersAndQueuesNothingNew()
    {
        SetupTransaction();
        SetupStore([_listing1], [], requestsDeleted: 0, pendingMailsDeleted: 0);
        _signal.Setup(s => s.Notify());

        await Handler().HandleAsync(_user, Ct);

        _emailSignal.Verify(s => s.Notify(), Times.Never);
    }
}
