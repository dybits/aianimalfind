using Main.Application.Abstractions;
using Main.Application.Erasure;
using Main.Application.Results;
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
    private readonly Mock<IPhotoFolderErasureProcessor> _folders = new(MockBehavior.Strict);
    private readonly Mock<IPhotoFolderErasureSignal> _signal = new(MockBehavior.Strict);
    private readonly FakeTimeProvider _time = new(ListingBuilder.Now);
    private readonly TestMeterFactory _meters = new();
    private readonly FakeLogger<EraseUserHandler> _logger = new();
    private readonly List<string> _journal = [];
    private int _commits;
    private int _runs;

    public void Dispose() => _meters.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private EraseUserHandler Handler() => new(
        _store.Object,
        _unitOfWork.Object,
        _outbox.Object,
        _folders.Object,
        _signal.Object,
        _time,
        new Main.Application.Observability.MainMetrics(_meters),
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

    private void SetupStore(params Guid[] listingIds)
    {
        _store.Setup(s => s.UpsertErasedAuthorAsync(_user, ListingBuilder.Now, It.IsAny<CancellationToken>())).Returns(() => Step("author"));
        _store.Setup(s => s.GetListingIdsAsync(_user, It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                _journal.Add("ids");
                return Task.FromResult<IReadOnlyList<Guid>>(listingIds);
            });
        _store.Setup(s => s.DeleteReportsOfAuthorListingsAsync(_user, It.IsAny<CancellationToken>())).Returns(() => Count("reports", 0));
        _store.Setup(s => s.DeletePhotoUploadedMessagesAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>())).Returns(() => Count("outbox-photo", 0));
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
    public async Task Erase_RunsEveryStepInOrderInOneTransactionUnderTheUserLock()
    {
        SetupTransaction();
        SetupStore(_listing1, _listing2);
        _folders.Setup(f => f.TryEraseAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);

        var result = await Handler().HandleAsync(_user, Ct);

        result.Status.ShouldBe(ResultStatus.Ok);
        result.Value.ShouldBe(new EraseUserResult(2, 0));
        _journal.ShouldBe(
            [
                "lock", "author", "ids", "reports", "outbox-photo", "listings", "comments", "actor-emails", "folders",
                $"erased:{_listing1:N}", $"erased:{_listing2:N}", "save",
            ],
            "reports go before listings (NO ACTION keys); the lock is first; one save at the end");
        _commits.ShouldBe(1);
        _runs.ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-2/S1")]
    public async Task Erase_PassesTheListingIdsToTheOutboxCleanupAndTheFolderRows()
    {
        SetupTransaction();
        SetupStore(_listing1, _listing2);
        _folders.Setup(f => f.TryEraseAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);

        await Handler().HandleAsync(_user, Ct);

        _store.Verify(s => s.DeletePhotoUploadedMessagesAsync(It.Is<IReadOnlyCollection<Guid>>(ids => ids.SequenceEqual(new[] { _listing1, _listing2 })), It.IsAny<CancellationToken>()), Times.Once);
        _store.Verify(s => s.AddFolderErasuresAsync(It.Is<IReadOnlyCollection<Guid>>(ids => ids.SequenceEqual(new[] { _listing1, _listing2 })), ListingBuilder.Now, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-2/S1")]
    public async Task Erase_DeletesTheBlobFoldersOnlyAfterTheCommit()
    {
        SetupTransaction();
        SetupStore(_listing1);
        var commitsWhenDeleted = -1;
        _folders.Setup(f => f.TryEraseAsync(_listing1, CancellationToken.None))
            .Returns(() =>
            {
                commitsWhenDeleted = _commits;
                return Task.FromResult(true);
            });

        await Handler().HandleAsync(_user, Ct);

        commitsWhenDeleted.ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-2/S2")]
    public async Task Erase_WhenABlobFolderFails_StillSucceeds_CountsItPending_AndSignalsTheRetrier()
    {
        SetupTransaction();
        SetupStore(_listing1, _listing2);
        _folders.Setup(f => f.TryEraseAsync(_listing1, It.IsAny<CancellationToken>())).ReturnsAsync(false);
        _folders.Setup(f => f.TryEraseAsync(_listing2, It.IsAny<CancellationToken>())).ReturnsAsync(true);
        _signal.Setup(s => s.Notify());

        var result = await Handler().HandleAsync(_user, Ct);

        result.Status.ShouldBe(ResultStatus.Ok);
        result.Value.ShouldBe(new EraseUserResult(2, 1));
        _signal.Verify(s => s.Notify(), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-2/S2")]
    public async Task Erase_WhenEveryFolderIsDeleted_DoesNotSignalTheRetrier()
    {
        SetupTransaction();
        SetupStore(_listing1);
        _folders.Setup(f => f.TryEraseAsync(_listing1, It.IsAny<CancellationToken>())).ReturnsAsync(true);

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
        _folders.VerifyNoOtherCalls();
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
        _folders.VerifyNoOtherCalls();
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
        _folders.VerifyNoOtherCalls();
        _logger.Collector.GetSnapshot().Single(r => r.Id.Id == 8401).Message.ShouldNotContain("windows.net");
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-2/S1")]
    public async Task Erase_WhenTheTransactionRunsAgainAfterATransientFault_StartsFromNothing()
    {
        SetupTransaction(runs: 2);
        SetupStore(_listing1);
        _folders.Setup(f => f.TryEraseAsync(_listing1, It.IsAny<CancellationToken>())).ReturnsAsync(true);

        var result = await Handler().HandleAsync(_user, Ct);

        result.Value.ShouldBe(new EraseUserResult(1, 0));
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
        _folders.Setup(f => f.TryEraseAsync(_listing1, It.IsAny<CancellationToken>())).ReturnsAsync(true);
        using var collector = new MetricCollector<long>(_meters, "AIAnimalFind.Main", "main.erasure.users");

        await Handler().HandleAsync(_user, Ct);

        collector.GetMeasurementSnapshot().ShouldHaveSingleItem().Value.ShouldBe(1);
        var log = _logger.Collector.GetSnapshot().Single(r => r.Id.Id == 8701);
        log.Message.ShouldBe($"User {_user} erased: 1 listings, 0 photo folders still pending.");
    }

    [Fact]
    public void Gauge_ReportsTheLastPendingCountSetByTheRetrier()
    {
        var metrics = new Main.Application.Observability.MainMetrics(_meters);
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
        _folders.Setup(f => f.TryEraseAsync(_listing1, It.IsAny<CancellationToken>())).ReturnsAsync(true);

        await Handler().HandleAsync(_user, Ct);

        _outbox.Verify(o => o.AddListingErased(_listing1, ListingBuilder.Now), Times.Once);
        _outbox.VerifyNoOtherCalls();
    }
}
