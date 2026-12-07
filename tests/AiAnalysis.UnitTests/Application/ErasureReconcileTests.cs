using AiAnalysis.Application.Abstractions;
using AiAnalysis.Application.Maintenance;
using AiAnalysis.Application.Reconcile;
using AiAnalysis.Domain;
using AiAnalysis.UnitTests.TestSupport;
using AIAnimalFind.Contracts.Ai;
using Microsoft.Extensions.Logging.Testing;
using Moq;

namespace AiAnalysis.UnitTests.Application;

/// <summary>Account erasure on the AI side (FEAT-026, ADR-0038): the erasure tombstone, the order of the steps, retries, the late-result guard and the daily backstop.</summary>
public sealed class ErasureReconcileTests : IDisposable
{
    private static readonly string _name = ChainHarness.ListingId.ToString("N") + ".json";
    private static readonly Guid _counterpartId = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private const string Etag = "\"0x8DBERASED\"";

    private readonly ChainHarness _h = new();
    private readonly Mock<IListingStateReader> _reader = new();
    private readonly Mock<IAiResultsWriter> _results = new();
    private readonly Mock<IMaintenanceMarker> _marker = new();
    private readonly List<string> _journal = [];
    private readonly FakeLogger<ReconcileListingHandler> _handlerLogger = new();

    public ErasureReconcileTests()
    {
        _results.Setup(r => r.DeleteResultsAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .Callback<Guid, CancellationToken>((id, _) => _journal.Add($"delete-results:{(id == ChainHarness.ListingId ? "own" : "other")}:{(_h.Repo.Listings.ContainsKey(id) ? "row-present" : "row-gone")}"))
            .Returns(Task.CompletedTask);
        _marker.Setup(m => m.SetNextDueAsync(It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        _h.Results.Setup(r => r.WriteMatchesAsync(It.IsAny<ListingMatchesV1>(), It.IsAny<CancellationToken>()))
            .Callback<ListingMatchesV1, CancellationToken>((document, _) =>
            {
                _h.Written.Add(document);
                _journal.Add($"write-doc:{document.ListingId:N}");
            })
            .Returns(Task.CompletedTask);
        _h.StateRemover.Setup(r => r.DeleteIfUnchangedAsync(It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .Callback<string, string?, CancellationToken>((name, etag, _) =>
            {
                _h.RemovedTombstones.Add((name, etag));
                _journal.Add("delete-tombstone");
            })
            .ReturnsAsync(StateDeleteResult.Deleted);
    }

    public void Dispose() => _h.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private ReconcileListingHandler Handler() =>
        new(_reader.Object, _h.Repo, _h.Repo, _results.Object, _marker.Object, _h.Runner, _h.MatchRepo, _h.Projector, _h.EraserFor(_results.Object), _h.ErasureGuard, _handlerLogger);

    private static ListingStateV1 Tombstone(long version, Guid? id = null) => new()
    {
        SchemaVersion = 1,
        ListingId = id ?? ChainHarness.ListingId,
        Version = version,
        ChangedAt = ChainHarness.Now,
        Status = "Deleted",
    };

    private void ServeErased(Guid? id = null)
    {
        var name = (id ?? ChainHarness.ListingId).ToString("N") + ".json";
        _reader.Setup(r => r.ReadAsync(name, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new StateDocumentRead(StateReadStatus.Read, Tombstone(ListingStateV1.ErasedVersion, id), Etag));
    }

    private AiListing SeedCounterpart(Guid id, long version = 1)
    {
        var other = AiListing.Create(id);
        other.ApplyState(version, AiListingStatus.Active, ChainHarness.Now.AddDays(-1), ListingKind.Found, SpeciesKind.Dog, new DateOnly(2026, 10, 19), new GeoPoint(54.7, 25.3), new byte[32]);
        other.SetEmbedding("embedding-1/t2", new float[ListingEmbedding.Dimensions], new byte[32], ChainHarness.Now);
        other.SetAnalysisState(AnalysisState.Analysed, ListingNotice.None);
        _h.Repo.Seed(other, 1);
        return other;
    }

    private void SeedPairWith(Guid counterpart, Guid? own = null) =>
        _h.MatchRepo.Seed(new MatchCandidate(own ?? ChainHarness.ListingId, counterpart, 0.9m, 0.9m, 100, 0, 7, "embedding-1/t2", ChainHarness.Now));

    // ---- the erasure tombstone ----

    [Fact]
    [Trait("AC", "FEAT-026/US-1/S1")]
    [Trait("AC", "FEAT-026/US-2/S1")]
    public async Task Erasure_WithARow_PurgesInOrderAndDeletesTheTombstoneLastWithTheReadEtag()
    {
        _h.SeedListing(2, author: 7);
        SeedCounterpart(_counterpartId);
        SeedPairWith(_counterpartId);
        _h.Repo.AuthorCalls.Add((Convert.ToHexString(Enumerable.Repeat((byte)7, 32).ToArray()), ChainHarness.Now));
        ServeErased();

        await Handler().HandleAsync(_name, Ct);

        _h.Repo.Listings.ContainsKey(ChainHarness.ListingId).ShouldBeFalse();
        _h.MatchRepo.Pairs.ShouldBeEmpty();
        _h.Repo.AuthorCalls.ShouldBeEmpty();
        _h.Repo.AuthorCallDeletes.ShouldBe([Convert.ToHexString(Enumerable.Repeat((byte)7, 32).ToArray())]);
        _journal.ShouldBe(
        [
            "delete-results:own:row-present",
            $"write-doc:{_counterpartId:N}",
            "delete-tombstone",
        ]);
        _h.RemovedTombstones.ShouldBe([(_name, Etag)]);
        var rewritten = _h.Written.ShouldHaveSingleItem();
        rewritten.ListingId.ShouldBe(_counterpartId);
        rewritten.Matches.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-026/US-1/S3")]
    public async Task Erasure_ForAListingTheAiNeverSaw_DeletesNoAuthorCalls_ButRemovesResultsAndTombstone()
    {
        ServeErased();

        await Handler().HandleAsync(_name, Ct);

        _h.Repo.AuthorCallDeletes.ShouldBeEmpty();
        _journal.ShouldBe(["delete-results:own:row-gone", "delete-tombstone"]);
        _h.RemovedTombstones.ShouldBe([(_name, Etag)]);
    }

    [Fact]
    [Trait("AC", "FEAT-026/US-1/S4")]
    public async Task Erasure_RepeatedDelivery_RunsAgainWithoutError()
    {
        _h.SeedListing(1);
        ServeErased();
        var handler = Handler();

        await handler.HandleAsync(_name, Ct);
        await handler.HandleAsync(_name, Ct);

        _h.RemovedTombstones.Count.ShouldBe(2);
        _h.Repo.AuthorCallDeletes.Count.ShouldBe(1, "the second run finds no row, so the author reference is unknown");
    }

    [Theory]
    [InlineData(StateDeleteResult.AlreadyGone)]
    [InlineData(StateDeleteResult.Changed)]
    [InlineData(StateDeleteResult.Deleted)]
    [Trait("AC", "FEAT-026/US-1/S4")]
    public async Task Erasure_TombstoneDeleteAnswers_AreAllSuccess(StateDeleteResult answer)
    {
        _h.SeedListing(1);
        ServeErased();
        _h.StateRemover.Setup(r => r.DeleteIfUnchangedAsync(It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync(answer);

        await Should.NotThrowAsync(() => Handler().HandleAsync(_name, Ct));

        _h.Repo.Listings.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-026/US-4/S2")]
    public async Task Erasure_Forbidden_KeepsThePurge_LogsTheErrorAndDoesNotThrow()
    {
        _h.SeedListing(1);
        ServeErased();
        _h.StateRemover.Setup(r => r.DeleteIfUnchangedAsync(It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync(StateDeleteResult.Forbidden);

        await Handler().HandleAsync(_name, Ct);

        _h.Repo.Listings.ShouldBeEmpty();
        _h.EraserLogger.Collector.GetSnapshot().ShouldContain(record => record.Id.Id == 9212);
    }

    [Fact]
    [Trait("AC", "FEAT-026/US-4/S1")]
    public async Task Erasure_PurgeStepFails_ThrowsAndNeverDeletesTheTombstone()
    {
        _h.SeedListing(1);
        ServeErased();
        _results.Setup(r => r.DeleteResultsAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ThrowsAsync(new InvalidOperationException("secret detail"));

        await Should.ThrowAsync<InvalidOperationException>(() => Handler().HandleAsync(_name, Ct));

        _h.StateRemover.Verify(r => r.DeleteIfUnchangedAsync(It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Never);
        var failure = _h.EraserLogger.Collector.GetSnapshot().Single(record => record.Id.Id == 9211);
        failure.Message.ShouldNotContain("secret");
        failure.Message.ShouldContain(ChainHarness.ListingId.ToString());
    }

    [Fact]
    [Trait("AC", "FEAT-026/US-4/S1")]
    public async Task Erasure_CounterpartRewriteFails_ThrowsAndNeverDeletesTheTombstone()
    {
        _h.SeedListing(1);
        SeedCounterpart(_counterpartId);
        SeedPairWith(_counterpartId);
        ServeErased();
        _h.Results.Setup(r => r.WriteMatchesAsync(It.IsAny<ListingMatchesV1>(), It.IsAny<CancellationToken>())).ThrowsAsync(new TimeoutException());

        await Should.ThrowAsync<TimeoutException>(() => Handler().HandleAsync(_name, Ct));

        _h.RemovedTombstones.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-026/US-4/S1")]
    public async Task Erasure_CounterpartRewriteFailsHalfway_SecondDeliveryCompletesTheRemainingCounterparts()
    {
        _h.SeedListing(1);
        var ids = new[] { Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001"), Guid.Parse("aaaaaaaa-0000-0000-0000-000000000002"), Guid.Parse("aaaaaaaa-0000-0000-0000-000000000003") };
        foreach (var id in ids)
        {
            SeedCounterpart(id);
            SeedPairWith(id);
        }

        ServeErased();
        var writes = 0;
        _h.Results.Setup(r => r.WriteMatchesAsync(It.IsAny<ListingMatchesV1>(), It.IsAny<CancellationToken>()))
            .Callback<ListingMatchesV1, CancellationToken>((document, _) =>
            {
                if (++writes == 2)
                {
                    throw new TimeoutException();
                }

                _h.Written.Add(document);
            })
            .Returns(Task.CompletedTask);
        var handler = Handler();

        await Should.ThrowAsync<TimeoutException>(() => handler.HandleAsync(_name, Ct));

        _h.RemovedTombstones.ShouldBeEmpty();
        _h.Repo.Listings.ContainsKey(ChainHarness.ListingId).ShouldBeTrue("row and pairs stay until every counterpart is rewritten");
        _h.MatchRepo.Pairs.Count.ShouldBe(3);

        await handler.HandleAsync(_name, Ct);

        _h.Written.Select(d => d.ListingId).Distinct().ShouldBe(ids, ignoreOrder: true);
        _h.Written.ShouldAllBe(d => d.Matches.Count == 0, "no document keeps the erased id");
        _h.MatchRepo.Pairs.ShouldBeEmpty();
        _h.Repo.Listings.ContainsKey(ChainHarness.ListingId).ShouldBeFalse();
        _h.RemovedTombstones.ShouldBe([(_name, Etag)]);
    }

    [Fact]
    [Trait("AC", "FEAT-026/BR-6")]
    public async Task Erasure_AuthorCallsDeleteFailsFirst_SecondDeliveryStillKnowsTheAuthorAndDeletesThem()
    {
        var listing = _h.SeedListing(1, author: 7);
        _h.Repo.AuthorCalls.Add((Convert.ToHexString(listing.AuthorRef), ChainHarness.Now));
        ServeErased();
        var calls = 0;
        _results.Setup(r => r.DeleteResultsAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .Returns(() => ++calls == 1 ? Task.FromException(new TimeoutException()) : Task.CompletedTask);
        var handler = Handler();

        await Should.ThrowAsync<TimeoutException>(() => handler.HandleAsync(_name, Ct));
        _h.Repo.Listings.ContainsKey(ChainHarness.ListingId).ShouldBeTrue("the row (and with it the author reference) stays while a step fails");
        _h.RemovedTombstones.ShouldBeEmpty();

        await handler.HandleAsync(_name, Ct);

        _h.Repo.AuthorCalls.ShouldBeEmpty();
        _h.Repo.Listings.ShouldBeEmpty();
        _h.RemovedTombstones.ShouldBe([(_name, Etag)]);
    }

    [Fact]
    [Trait("AC", "FEAT-026/US-2/S1")]
    public async Task Erasure_MoreCounterpartsThanTheCap_RewritesEveryOne()
    {
        _h.SeedListing(1);
        var count = _h.Matching.MaxCounterpartRewrites * 2 + 5;
        var ids = Enumerable.Range(0, count).Select(n => new Guid(n + 1, 0, 0, [0, 0, 0, 0, 0, 0, 0, 1])).ToList();
        foreach (var id in ids)
        {
            SeedCounterpart(id);
            SeedPairWith(id);
        }

        ServeErased();

        await Handler().HandleAsync(_name, Ct);

        _h.Written.Select(d => d.ListingId).ShouldBe(ids, ignoreOrder: true);
        _h.Written.ShouldAllBe(d => d.Matches.Count == 0);
        _h.ProjectorLogger.Collector.GetSnapshot().ShouldNotContain(record => record.Id.Id == 9203);
    }

    [Fact]
    [Trait("AC", "FEAT-026/US-2/S2")]
    public async Task Erasure_CounterpartWhoseOnlyPairWasTheErasedOne_GetsAnEmptyDocument_OthersKeepTheirPairs()
    {
        _h.SeedListing(1);
        var lonely = Guid.Parse("33333333-3333-3333-3333-333333333333");
        var busy = Guid.Parse("44444444-4444-4444-4444-444444444444");
        var third = Guid.Parse("55555555-5555-5555-5555-555555555555");
        SeedCounterpart(lonely);
        SeedCounterpart(busy);
        SeedCounterpart(third);
        SeedPairWith(lonely);
        SeedPairWith(busy);
        _h.MatchRepo.Seed(new MatchCandidate(third, busy, 0.8m, 0.8m, 100, 0, 7, "embedding-1/t2", ChainHarness.Now));
        ServeErased();

        await Handler().HandleAsync(_name, Ct);

        _h.Written.Single(d => d.ListingId == lonely).Matches.ShouldBeEmpty();
        _h.Written.Single(d => d.ListingId == busy).Matches.Select(m => m.CounterpartListingId).ShouldBe([third]);
        _h.Written.ShouldNotContain(d => d.ListingId == third);
    }

    [Fact]
    [Trait("AC", "FEAT-026/US-1/S6")]
    [Trait("AC", "FEAT-026/BR-9")]
    public async Task OrdinaryDeletedTombstone_KeepsTheOldBehaviour_NoAuthorCallsNoTombstoneDelete()
    {
        _h.SeedListing(1);
        _reader.Setup(r => r.ReadAsync(_name, It.IsAny<CancellationToken>())).ReturnsAsync(new StateDocumentRead(StateReadStatus.Read, Tombstone(ListingStateV1.PurgedVersion - 1), Etag));

        await Handler().HandleAsync(_name, Ct);

        _h.Repo.Listings.ShouldBeEmpty();
        _h.Repo.AuthorCallDeletes.ShouldBeEmpty();
        _h.StateRemover.Verify(r => r.DeleteIfUnchangedAsync(It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-026/US-4/S3")]
    public async Task Erasure_LogsCarryTheListingIdAndCountsOnly()
    {
        var listing = _h.SeedListing(1, author: 7);
        _h.Repo.AuthorCalls.Add((Convert.ToHexString(listing.AuthorRef), ChainHarness.Now));
        ServeErased();

        await Handler().HandleAsync(_name, Ct);

        var all = _h.EraserLogger.Collector.GetSnapshot().Concat(_handlerLogger.Collector.GetSnapshot()).ToList();
        all.ShouldContain(record => record.Id.Id == 9210);
        var hex = Convert.ToHexString(listing.AuthorRef);
        foreach (var record in all)
        {
            record.Message.ShouldNotContain(hex, Case.Insensitive);
            record.Message.ShouldNotContain(Etag);
            record.Message.ShouldNotContain("0707070707");
        }
    }

    // ---- the late-result guard ----

    [Fact]
    [Trait("AC", "FEAT-026/US-1/S2")]
    public async Task Guard_StateBlobPresent_DoesNothingBeyondTheOneRequest()
    {
        var seeded = _h.SeedListing(1);
        _h.StateReader.Setup(r => r.GetStateAsync(_name, It.IsAny<CancellationToken>())).ReturnsAsync(StateExistence.Present);

        await _h.ErasureGuard.EnsureNotErasedAsync(seeded.ListingId, [_counterpartId], Ct);

        _h.Repo.Listings.ContainsKey(seeded.ListingId).ShouldBeTrue();
        _h.StateReader.Verify(r => r.GetStateAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Once);
        _h.StateRemover.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-026/US-1/S2")]
    public async Task Guard_StateBlobMissing_PurgesAgainAndRewritesTheTouchedCounterparts_WithoutDeletingAnything()
    {
        _h.SeedListing(1, author: 7);
        SeedCounterpart(_counterpartId);
        SeedPairWith(_counterpartId);
        _h.StateReader.Setup(r => r.GetStateAsync(_name, It.IsAny<CancellationToken>())).ReturnsAsync(StateExistence.Missing);

        await _h.ErasureGuard.EnsureNotErasedAsync(ChainHarness.ListingId, [_counterpartId], Ct);

        _h.Repo.Listings.ContainsKey(ChainHarness.ListingId).ShouldBeFalse();
        _h.MatchRepo.Pairs.ShouldBeEmpty();
        _h.Written.ShouldContain(d => d.ListingId == _counterpartId && d.Matches.Count == 0);
        _h.StateRemover.Verify(r => r.DeleteIfUnchangedAsync(It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Never);
        _h.ErasureGuardLogger.Collector.GetSnapshot().ShouldContain(record => record.Id.Id == 9214);
    }

    [Fact]
    [Trait("AC", "FEAT-026/US-1/S2")]
    public async Task Guard_StateBlobIsTheErasureTombstone_FinishesTheErasureIncludingTheTombstone()
    {
        _h.SeedListing(1);
        _h.StateReader.Setup(r => r.GetStateAsync(_name, It.IsAny<CancellationToken>())).ReturnsAsync(StateExistence.Erased);

        await _h.ErasureGuard.EnsureNotErasedAsync(ChainHarness.ListingId, [], Ct);

        _h.Repo.Listings.ShouldBeEmpty();
        _h.RemovedTombstones.ShouldBe([(_name, null)]);
    }

    [Fact]
    [Trait("AC", "FEAT-026/US-1/S2")]
    public async Task Guard_RequestFails_PropagatesSoTheTriggerIsRetried()
    {
        _h.StateReader.Setup(r => r.GetStateAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ThrowsAsync(new TimeoutException());

        await Should.ThrowAsync<TimeoutException>(() => _h.ErasureGuard.EnsureNotErasedAsync(ChainHarness.ListingId, [], Ct));
    }

    [Fact]
    [Trait("AC", "FEAT-026/US-1/S2")]
    public async Task ChainRun_ErasedWhileItRan_EndsWithAPurgeOfWhatItWroteAndOfTheCounterpartsItTouched()
    {
        _h.SeedListing(1);
        SeedCounterpart(_counterpartId);
        _h.StateReader.Setup(r => r.GetStateAsync(_name, It.IsAny<CancellationToken>())).ReturnsAsync(StateExistence.Erased);

        await _h.RunAsync();

        _h.Repo.Listings.ContainsKey(ChainHarness.ListingId).ShouldBeFalse();
        _h.RemovedTombstones.ShouldBe([(_name, null)]);
        _h.StateReader.Verify(r => r.GetStateAsync(_name, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-026/US-1/S2")]
    public async Task ChainRun_ListingStillPresent_KeepsItsData()
    {
        _h.SeedListing(1);

        await _h.RunAsync();

        _h.Repo.Listings.ContainsKey(ChainHarness.ListingId).ShouldBeTrue();
        _h.StateReader.Verify(r => r.GetStateAsync(_name, It.IsAny<CancellationToken>()), Times.Once);
    }

    // ---- the daily backstop ----

    private DailyMaintenanceHandler Daily(IErasureTombstoneLister lister, IAiRepository? repository = null, TimeSpan? budget = null)
    {
        var letters = new Mock<IDeadLetterReader>();
        letters.Setup(l => l.ListAsync(It.IsAny<CancellationToken>())).ReturnsAsync([]);
        var marker = new Mock<IMaintenanceMarker>();
        marker.Setup(m => m.GetNextDueAsync(It.IsAny<CancellationToken>())).ReturnsAsync((DateTimeOffset?)null);
        marker.Setup(m => m.ClearAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        return new DailyMaintenanceHandler(marker.Object, letters.Object, lister, repository ?? _h.Repo, Handler(), _h.Runner, _h.Availability, _h.Metrics, _h.Time, _dailyLogger, budget is null ? null : Microsoft.Extensions.Options.Options.Create(new AiAnalysis.Application.AiOptions { ErasureSweepBudget = budget.Value }));
    }

    private readonly FakeLogger<DailyMaintenanceHandler> _dailyLogger = new();

    private static IErasureTombstoneLister Lister(bool truncated = false, params string[] names) =>
        Mock.Of<IErasureTombstoneLister>(l => l.ListAsync(It.IsAny<CancellationToken>()) == Task.FromResult(new ErasureTombstoneList(names, truncated)));

    [Fact]
    [Trait("AC", "FEAT-026/US-1/S5")]
    public async Task Daily_NothingDueAndNoTombstones_NeverOpensTheDatabase_ButListsOnce()
    {
        var strict = new Mock<IAiRepository>(MockBehavior.Strict);
        var lister = new Mock<IErasureTombstoneLister>();
        lister.Setup(l => l.ListAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new ErasureTombstoneList([], false));

        await Daily(lister.Object, strict.Object).RunAsync(Ct);

        strict.VerifyNoOtherCalls();
        lister.Verify(l => l.ListAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-026/US-1/S5")]
    public async Task Daily_TombstonesOnly_OpensTheDatabaseReconcilesEachAndWarns()
    {
        _h.SeedListing(1);
        var otherId = Guid.Parse("66666666-6666-6666-6666-666666666666");
        var otherName = otherId.ToString("N") + ".json";
        ServeErased();
        ServeErased(otherId);

        await Daily(Lister(false, _name, otherName)).RunAsync(Ct);

        _h.Repo.Listings.ShouldBeEmpty();
        _h.RemovedTombstones.Select(t => t.Name).ShouldBe([_name, otherName], ignoreOrder: true);
        _dailyLogger.Collector.GetSnapshot().ShouldContain(record => record.Id.Id == 9213);
        _dailyLogger.Collector.GetSnapshot().Single(record => record.Id.Id == 9121).Message.ShouldContain("2 erasure tombstones handled");
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-1/S5")]
    public async Task Daily_PurgeTombstonePending_IsFinishedByTheSweep_KeepingTheAuthorCounters()
    {
        var listing = _h.SeedListing(1, author: 7);
        _h.Repo.AuthorCalls.Add((Convert.ToHexString(listing.AuthorRef), ChainHarness.Now));
        _reader.Setup(r => r.ReadAsync(_name, It.IsAny<CancellationToken>())).ReturnsAsync(new StateDocumentRead(StateReadStatus.Read, Tombstone(ListingStateV1.PurgedVersion), Etag));

        await Daily(Lister(false, _name)).RunAsync(Ct);

        _h.Repo.Listings.ShouldBeEmpty();
        _h.RemovedTombstones.ShouldBe([(_name, Etag)]);
        _h.Repo.AuthorCallDeletes.ShouldBeEmpty();
        _h.Repo.AuthorCalls.ShouldHaveSingleItem();
    }

    [Fact]
    [Trait("AC", "FEAT-026/US-4/S1")]
    public async Task Daily_OneFailingTombstone_DoesNotStopTheNext()
    {
        _h.SeedListing(1);
        var otherId = Guid.Parse("66666666-6666-6666-6666-666666666666");
        var otherName = otherId.ToString("N") + ".json";
        _reader.Setup(r => r.ReadAsync(_name, It.IsAny<CancellationToken>())).ThrowsAsync(new TimeoutException());
        ServeErased(otherId);

        await Daily(Lister(false, _name, otherName)).RunAsync(Ct);

        _h.RemovedTombstones.Select(t => t.Name).ShouldBe([otherName]);
        _dailyLogger.Collector.GetSnapshot().ShouldContain(record => record.Id.Id == 9122);
    }

    [Fact]
    [Trait("AC", "FEAT-026/NFR-Budget")]
    public async Task Daily_ErasureLoopOverItsBudget_StopsLogsTheErrorAndStillRunsTheRoutineSteps()
    {
        var names = Enumerable.Range(1, 3).Select(n => new Guid(n, 0, 0, [0, 0, 0, 0, 0, 0, 0, 9])).ToList();
        foreach (var id in names)
        {
            ServeErased(id);
        }

        // The first tombstone takes five minutes (a slow database), more than the four-minute budget.
        _h.StateRemover.Setup(r => r.DeleteIfUnchangedAsync(It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .Callback<string, string?, CancellationToken>((name, etag, _) =>
            {
                _h.RemovedTombstones.Add((name, etag));
                _h.Time.Advance(TimeSpan.FromMinutes(5));
            })
            .ReturnsAsync(StateDeleteResult.Deleted);
        var repository = new Mock<IAiRepository>();
        repository.Setup(r => r.GetPurgeDueAsync(It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        repository.Setup(r => r.GetResumableAsync(It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        repository.Setup(r => r.GetNextDueAsync(It.IsAny<CancellationToken>())).ReturnsAsync((DateTimeOffset?)null);
        var lister = Lister(false, [.. names.Select(id => id.ToString("N") + ".json")]);

        await Daily(lister, repository.Object, TimeSpan.FromMinutes(4)).RunAsync(Ct);

        _h.RemovedTombstones.Count.ShouldBe(1, "the loop stopped after the budget was used up; the rest stays for the next run");
        _dailyLogger.Collector.GetSnapshot().ShouldContain(record => record.Id.Id == 9215 && record.Level == Microsoft.Extensions.Logging.LogLevel.Error);
        repository.Verify(r => r.GetPurgeDueAsync(It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Once);
        repository.Verify(r => r.GetNextDueAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-026/NFR-Budget")]
    public async Task Daily_ErasureLoopWithinItsBudget_HandlesEveryTombstoneAndLogsNoTruncation()
    {
        var names = Enumerable.Range(1, 3).Select(n => new Guid(n, 0, 0, [0, 0, 0, 0, 0, 0, 0, 9])).ToList();
        foreach (var id in names)
        {
            ServeErased(id);
        }

        await Daily(Lister(false, [.. names.Select(id => id.ToString("N") + ".json")]), budget: TimeSpan.FromMinutes(4)).RunAsync(Ct);

        _h.RemovedTombstones.Count.ShouldBe(3);
        _dailyLogger.Collector.GetSnapshot().ShouldNotContain(record => record.Id.Id == 9215);
    }

    [Fact]
    [Trait("AC", "FEAT-026/US-1/S5")]
    public async Task Daily_TruncatedList_IsLoggedAndTheRestWaitsForTomorrow()
    {
        ServeErased();

        await Daily(Lister(true, _name)).RunAsync(Ct);

        _dailyLogger.Collector.GetSnapshot().ShouldContain(record => record.Id.Id == 9215);
    }

    [Fact]
    [Trait("AC", "FEAT-026/US-4/S2")]
    public async Task Daily_ForbiddenDelete_LogsTheErrorEveryRun_AndTheListingStaysPurged()
    {
        ServeErased();
        _h.StateRemover.Setup(r => r.DeleteIfUnchangedAsync(It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync(StateDeleteResult.Forbidden);
        var daily = Daily(Lister(false, _name));

        await daily.RunAsync(Ct);
        await daily.RunAsync(Ct);

        _h.EraserLogger.Collector.GetSnapshot().Count(record => record.Id.Id == 9212).ShouldBe(2);
    }
}
