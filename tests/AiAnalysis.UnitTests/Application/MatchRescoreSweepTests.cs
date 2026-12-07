using AiAnalysis.Application.Abstractions;
using AiAnalysis.Application.Chain;
using AiAnalysis.Application.Maintenance;
using AiAnalysis.Application.Matching;
using AiAnalysis.Application.Reconcile;
using AiAnalysis.Domain;
using AiAnalysis.UnitTests.TestSupport;
using AIAnimalFind.Contracts.Ai;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using Moq;

namespace AiAnalysis.UnitTests.Application;

/// <summary>An in-memory control blob that records every state it was given.</summary>
internal sealed class FakeScoringControlStore : IScoringControlStore
{
    public ScoringControlState? State { get; set; }

    public List<ScoringControlState> Writes { get; } = [];

    public int Reads { get; private set; }

    public Task<ScoringControlState?> ReadAsync(CancellationToken cancellationToken)
    {
        Reads++;
        return Task.FromResult(State);
    }

    public Task WriteAsync(ScoringControlState state, CancellationToken cancellationToken)
    {
        State = state;
        Writes.Add(state);
        return Task.CompletedTask;
    }
}

/// <summary>FEAT-032 T8: the fingerprint-triggered rescoring sweep and its place in the daily run.</summary>
public sealed class MatchRescoreSweepTests : IDisposable
{
    private static readonly DateOnly _date = new(2026, 10, 19);

    private readonly ChainHarness _h = new();
    private readonly FakeScoringControlStore _control = new();
    private readonly Mock<IMaintenanceMarker> _marker = new();
    private readonly Mock<IDeadLetterReader> _letters = new();
    private readonly Mock<IErasureTombstoneLister> _tombstones = new();
    private readonly FakeLogger<MatchRescoreSweep> _log = new();
    private readonly FakeLogger<DailyMaintenanceHandler> _handlerLog = new();

    public MatchRescoreSweepTests()
    {
        _marker.Setup(m => m.GetNextDueAsync(It.IsAny<CancellationToken>())).ReturnsAsync((DateTimeOffset?)null);
        _marker.Setup(m => m.ClearAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        _letters.Setup(l => l.ListAsync(It.IsAny<CancellationToken>())).ReturnsAsync([]);
        _tombstones.Setup(t => t.ListAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new ErasureTombstoneList([], false));
    }

    public void Dispose() => _h.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private string Id => EmbeddingText.EmbeddingId(_h.Embeddings.Object.ModelId);

    private string Fingerprint => ScoringFingerprint.Compute(_h.Matching, Id);

    private MatchRescoreSweep Sweep() => new(
        _control, _h.Repo, _h.Runner, _h.Matcher, _h.Projector, _h.ErasureGuard, _h.Embeddings.Object, Options.Create(_h.Matching), Options.Create(_h.Ai), _h.Time, _h.Metrics, _log);

    private static Guid ListingGuid(int n) => Guid.Parse($"00000000-0000-0000-0000-{n:D12}");

    /// <summary>An Active listing with a current embedding (and a work row) that the sweep can match.</summary>
    private AiListing Seed(int n, ListingKind kind = ListingKind.Lost, string embeddingId = "embedding-1/t2")
    {
        var listing = AiListing.Create(ListingGuid(n));
        listing.ApplyState(1, AiListingStatus.Active, ChainHarness.Now.AddDays(-1), kind, SpeciesKind.Dog, _date, new GeoPoint(54.7, 25.3), Enumerable.Repeat((byte)n, 32).ToArray());
        listing.SetEmbedding(embeddingId, new float[ListingEmbedding.Dimensions], new byte[32], ChainHarness.Now);
        listing.SetAnalysisState(AnalysisState.Analysed, ListingNotice.None);
        listing.EnsureWork();
        _h.Repo.Seed(listing, 1);
        return listing;
    }

    // ---- due ----

    [Fact]
    [Trait("AC", "FEAT-032/US-3/S1")]
    public async Task IsDue_NoStateOrOtherFingerprintOrOpenSweep_True_EqualCompleted_False()
    {
        (await Sweep().IsDueAsync(Ct)).ShouldBeTrue();

        _control.State = new ScoringControlState("other", 2, null, true, ChainHarness.Now);
        (await Sweep().IsDueAsync(Ct)).ShouldBeTrue();

        _control.State = new ScoringControlState(Fingerprint, 2, null, false, ChainHarness.Now);
        (await Sweep().IsDueAsync(Ct)).ShouldBeTrue();

        _control.State = new ScoringControlState(Fingerprint, 2, null, true, ChainHarness.Now);
        (await Sweep().IsDueAsync(Ct)).ShouldBeFalse();
    }

    // ---- run ----

    [Fact]
    [Trait("AC", "FEAT-032/US-3/S1")]
    public async Task Run_MatchesEveryActiveListing_WritesFlaggedDocuments_RecordsTheFingerprint_AndCallsNoModel()
    {
        var lost = Seed(1);
        var found = Seed(2, ListingKind.Found);
        _h.MatchQuery.Rows.Add(new MatchCandidateRow(found.ListingId, _date, 0.05, 500));
        _h.MatchQuery.Rows.Add(new MatchCandidateRow(lost.ListingId, _date, 0.05, 500));

        await Sweep().RunAsync(Ct);

        _h.Written.ShouldNotBeEmpty();
        _h.Written.ShouldAllBe(document => document.Recomputed);
        _h.Written.Select(document => document.ListingId).ShouldContain(lost.ListingId);
        _control.State.ShouldNotBeNull().Completed.ShouldBeTrue();
        _control.State.Fingerprint.ShouldBe(Fingerprint);
        _h.Extractor.Verify(e => e.ExtractAsync(It.IsAny<ExtractionRequest>(), It.IsAny<CancellationToken>()), Times.Never);
        _h.ContextExtractor.Verify(e => e.ExtractAsync(It.IsAny<ContextExtractionRequest>(), It.IsAny<CancellationToken>()), Times.Never);
        _h.Embeddings.Verify(e => e.EmbedAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        (await Sweep().IsDueAsync(Ct)).ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-032/US-3/S1")]
    public async Task Run_AlreadyCompletedForTheFingerprint_DoesNothing()
    {
        Seed(1);
        _control.State = new ScoringControlState(Fingerprint, 2, null, true, ChainHarness.Now);

        await Sweep().RunAsync(Ct);

        _control.Writes.ShouldBeEmpty();
        _h.Written.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-032/US-3/S1")]
    public async Task Run_NormalDocumentsOutsideTheSweepAreNotFlagged()
    {
        Seed(1);
        await Sweep().RunAsync(Ct);
        _h.Written.Clear();

        await _h.Projector.WriteAsync((await _h.Repo.GetListingAsync(ListingGuid(1), Ct))!, Ct);

        _h.Written.ShouldHaveSingleItem().Recomputed.ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-032/US-3/S1")]
    public async Task Run_BudgetUsedUp_StopsWithTheCursor_AndTheNextRunContinuesAfterIt()
    {
        for (var n = 1; n <= 3; n++)
        {
            Seed(n);
        }

        // Every written document costs six minutes of the five-minute budget.
        _h.Results.Setup(r => r.WriteMatchesAsync(It.IsAny<ListingMatchesV1>(), It.IsAny<CancellationToken>()))
            .Callback<ListingMatchesV1, CancellationToken>((document, _) =>
            {
                _h.Written.Add(document);
                _h.Time.Advance(TimeSpan.FromMinutes(6));
            })
            .Returns(Task.CompletedTask);

        await Sweep().RunAsync(Ct);

        _control.State.ShouldNotBeNull().Completed.ShouldBeFalse();
        _control.State.Phase.ShouldBe(2);
        // The page of 20 was cut after the first listing: the cursor is the first listing.
        _control.State.Cursor.ShouldBe(ListingGuid(1));
        _h.Written.Select(document => document.ListingId).Distinct().ShouldBe([ListingGuid(1)]);
        (await Sweep().IsDueAsync(Ct)).ShouldBeTrue();

        _h.Written.Clear();
        _h.Results.Setup(r => r.WriteMatchesAsync(It.IsAny<ListingMatchesV1>(), It.IsAny<CancellationToken>()))
            .Callback<ListingMatchesV1, CancellationToken>((document, _) => _h.Written.Add(document))
            .Returns(Task.CompletedTask);
        await Sweep().RunAsync(Ct);

        _control.State.Completed.ShouldBeTrue();
        _h.Written.Select(document => document.ListingId).Distinct().ShouldBe([ListingGuid(2), ListingGuid(3)], ignoreOrder: true);
    }

    [Fact]
    [Trait("AC", "FEAT-032/US-3/S1")]
    public async Task Run_CursorIsPersistedEveryTwentyListings()
    {
        for (var n = 1; n <= 45; n++)
        {
            Seed(n);
        }

        await Sweep().RunAsync(Ct);

        var phaseTwo = _control.Writes.Where(state => state is { Phase: 2, Completed: false, Cursor: not null }).Select(state => state.Cursor).ToList();
        phaseTwo.ShouldBe([ListingGuid(20), ListingGuid(40), ListingGuid(45)]);
        _control.State.ShouldNotBeNull().Completed.ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-032/US-3/S1")]
    public async Task Run_LeaseHeld_SkipsTheListing_WritesNothingForIt_AndStillCompletes()
    {
        var held = Seed(1);
        Seed(2);
        await _h.Repo.TryAcquireLeaseAsync(held.ListingId, Guid.NewGuid(), _h.Time.GetUtcNow(), TimeSpan.FromMinutes(5), Ct);

        await Sweep().RunAsync(Ct);

        _h.Written.Select(document => document.ListingId).ShouldNotContain(held.ListingId);
        _h.Written.Select(document => document.ListingId).ShouldContain(ListingGuid(2));
        _control.State.ShouldNotBeNull().Completed.ShouldBeTrue();
        _log.Collector.GetSnapshot().ShouldContain(record => record.Id.Id == 9206);
    }

    [Fact]
    [Trait("AC", "FEAT-032/US-3/S1")]
    public async Task Run_AFailingListing_KeepsTheSweepOpen_AndFreezesTheCursorBeforeIt()
    {
        Seed(1);
        Seed(2);
        Seed(3);
        _h.MatchQuery.Failure = new InvalidOperationException("sql down");

        await Sweep().RunAsync(Ct);

        _control.State.ShouldNotBeNull().Completed.ShouldBeFalse();
        _control.State.Phase.ShouldBe(2);
        _control.State.Cursor.ShouldBeNull();
        (await Sweep().IsDueAsync(Ct)).ShouldBeTrue();
        _log.Collector.GetSnapshot().Count(record => record.Id.Id == 9207).ShouldBe(3);
        _log.Collector.GetSnapshot().ShouldNotContain(record => record.Message.Contains("sql down", StringComparison.Ordinal));
    }

    [Fact]
    [Trait("AC", "FEAT-032/US-3/S1")]
    public async Task Run_ChangedEmbeddingId_ReEmbedsFirst_WithoutAnyLanguageModelCall_ThenMatches()
    {
        _h.SeedListing(1);
        await _h.RunAsync();
        var modelCalls = _h.Calls;
        var embeddedBefore = _h.EmbeddedTexts.Count;
        _h.Written.Clear();

        // The text version / model changed: the embedding id differs from the stored one.
        _h.Embeddings.SetupGet(e => e.ModelId).Returns("embedding-2");

        await Sweep().RunAsync(Ct);

        _h.Calls.ShouldBe(modelCalls);
        _h.EmbeddedTexts.Count.ShouldBe(embeddedBefore + 1);
        (await _h.Repo.GetListingAsync(ChainHarness.ListingId, Ct))!.Embedding!.ModelId.ShouldBe("embedding-2/t2");
        _h.Written.ShouldAllBe(document => document.Recomputed);
        var phases = _control.Writes.Select(state => (state.Phase, state.Completed)).ToList();
        phases.IndexOf((2, false)).ShouldBeGreaterThan(-1);
        phases.ShouldBe(phases.OrderBy(entry => entry.Phase).ThenBy(entry => entry.Completed).ToList());
        _control.State.ShouldNotBeNull().Completed.ShouldBeTrue();
    }

    // ---- review fixes: poison listing, phase 1 failure, embedding not refreshed ----

    [Fact]
    [Trait("AC", "FEAT-032/US-3/S1")]
    public async Task Run_APoisonListing_IsGivenUpAfterThreeNights_SoTheSweepFinishes_AndIsNotDueAgain()
    {
        var poison = Seed(2);
        Seed(1);
        Seed(3);
        _h.Results.Setup(r => r.WriteMatchesAsync(It.Is<ListingMatchesV1>(d => d.ListingId == poison.ListingId), It.IsAny<CancellationToken>())).ThrowsAsync(new InvalidOperationException("poison"));

        await Sweep().RunAsync(Ct);
        _control.State.ShouldNotBeNull().Completed.ShouldBeFalse();
        _control.State.Failed.ShouldNotBeNull()[poison.ListingId].ShouldBe(1);
        await Sweep().RunAsync(Ct);
        _control.State.Completed.ShouldBeFalse();
        _control.State.Failed![poison.ListingId].ShouldBe(2);

        await Sweep().RunAsync(Ct);

        _control.State.Completed.ShouldBeTrue();
        _control.State.Failed![poison.ListingId].ShouldBe(3);
        (await Sweep().IsDueAsync(Ct)).ShouldBeFalse();
        _log.Collector.GetSnapshot().ShouldContain(record => record.Id.Id == 9208);
        _log.Collector.GetSnapshot().ShouldNotContain(record => record.Message.Contains("poison", StringComparison.Ordinal));
        _h.Written.Select(document => document.ListingId).ShouldContain(ListingGuid(1));
        _h.Written.Select(document => document.ListingId).ShouldContain(ListingGuid(3));
    }

    [Fact]
    [Trait("AC", "FEAT-032/US-3/S1")]
    public async Task Run_AGivenUpListing_IsSkippedWithoutBeingTriedAgain()
    {
        var poison = Seed(1);
        _control.State = new ScoringControlState(Fingerprint, 2, null, false, ChainHarness.Now, new Dictionary<Guid, int> { [poison.ListingId] = 3 });
        _h.MatchQuery.Failure = new InvalidOperationException("must not be called");

        await Sweep().RunAsync(Ct);

        _control.State.ShouldNotBeNull().Completed.ShouldBeTrue();
        _h.MatchQuery.Requests.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-032/US-3/S1")]
    public async Task Run_APhase1Failure_DoesNotBlockPhase2ForTheOtherListings_AndPhase1IsTakenUpAgain()
    {
        _h.SeedListing(1);
        await _h.RunAsync();
        _h.Embeddings.SetupGet(e => e.ModelId).Returns("embedding-2");
        var other = Seed(5, embeddingId: "embedding-2/t2");
        _h.Embeddings.Setup(e => e.EmbedAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ThrowsAsync(new InvalidOperationException("embedding down"));
        _h.Written.Clear();

        await Sweep().RunAsync(Ct);

        _h.Written.Select(document => document.ListingId).ShouldContain(other.ListingId);
        var state = _control.State.ShouldNotBeNull();
        state.Completed.ShouldBeFalse();
        state.Phase1Open.ShouldBeTrue();
        state.Failed.ShouldNotBeNull()[ChainHarness.ListingId].ShouldBe(1);
        (await Sweep().IsDueAsync(Ct)).ShouldBeTrue();

        // The next night phase 1 works again; when the embedding is back the sweep completes.
        _h.Embeddings.Setup(e => e.EmbedAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(new float[ListingEmbedding.Dimensions]);
        await Sweep().RunAsync(Ct);

        _control.State.Completed.ShouldBeTrue();
        _control.State.Phase1Open.ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-032/US-3/S1")]
    public async Task Run_ReEmbedThatChangedNothing_IsSkippedNotOk()
    {
        _h.SeedListing(1);
        await _h.RunAsync();
        _h.Embeddings.SetupGet(e => e.ModelId).Returns("embedding-2");
        var calls = _h.EmbeddedTexts.Count;
        // Another invocation holds the lease, so the chain run does nothing and the listing keeps its old embedding id.
        await _h.Repo.TryAcquireLeaseAsync(ChainHarness.ListingId, Guid.NewGuid(), _h.Time.GetUtcNow(), TimeSpan.FromMinutes(5), Ct);
        using var metrics = new System.Diagnostics.Metrics.MeterListener();
        var results = new List<string>();
        metrics.InstrumentPublished = (instrument, listener) =>
        {
            if (instrument.Name == "ai.rescore.listings")
            {
                listener.EnableMeasurementEvents(instrument);
            }
        };
        metrics.SetMeasurementEventCallback<long>((_, _, tags, _) => results.Add(tags[0].Value!.ToString()!));
        metrics.Start();

        await Sweep().RunAsync(Ct);

        _h.EmbeddedTexts.Count.ShouldBe(calls);
        (await _h.Repo.GetListingAsync(ChainHarness.ListingId, Ct))!.Embedding!.ModelId.ShouldBe("embedding-1/t2");
        results.ShouldNotContain("ok");
        results.ShouldContain("skipped");
        _log.Collector.GetSnapshot().ShouldContain(record => record.Id.Id == 9206 && record.Message.Contains("not refreshed", StringComparison.Ordinal));
    }

    [Fact]
    [Trait("AC", "FEAT-032/US-3/S1")]
    public async Task Run_TruncatedInPhase2_LogsPhase2()
    {
        for (var n = 1; n <= 2; n++)
        {
            Seed(n);
        }

        _h.Results.Setup(r => r.WriteMatchesAsync(It.IsAny<ListingMatchesV1>(), It.IsAny<CancellationToken>()))
            .Callback(() => _h.Time.Advance(TimeSpan.FromMinutes(6)))
            .Returns(Task.CompletedTask);

        await Sweep().RunAsync(Ct);

        _log.Collector.GetSnapshot().Single(record => record.Id.Id == 9205).Message.ShouldContain("phase 2");
    }

    // ---- the daily run ----

    private DailyMaintenanceHandler Handler(IAiRepository repository, bool withSweep = true) => new(
        _marker.Object,
        _letters.Object,
        _tombstones.Object,
        repository,
        new ReconcileListingHandler(Mock.Of<IListingStateReader>(), repository, _h.Repo, Mock.Of<IAiResultsWriter>(), _marker.Object, _h.Runner, _h.MatchRepo, _h.Projector, _h.EraserFor(Mock.Of<IAiResultsWriter>()), _h.ErasureGuard, new FakeLogger<ReconcileListingHandler>()),
        _h.Runner,
        _h.Availability,
        _h.Metrics,
        _h.Time,
        _handlerLog,
        null,
        withSweep ? Sweep() : null);

    [Fact]
    [Trait("AC", "FEAT-032/US-3/S1")]
    public async Task Daily_EqualFingerprintAndNoMarker_NeverOpensTheDatabase()
    {
        _control.State = new ScoringControlState(Fingerprint, 2, null, true, ChainHarness.Now);
        var strict = new Mock<IAiRepository>(MockBehavior.Strict);

        await Handler(strict.Object).RunAsync(Ct);

        strict.VerifyNoOtherCalls();
        _control.Reads.ShouldBeGreaterThan(0);
        _handlerLog.Collector.GetSnapshot().ShouldContain(record => record.Id.Id == 9120);
    }

    [Fact]
    [Trait("AC", "FEAT-032/US-3/S1")]
    public async Task Daily_DifferentFingerprint_RunsTheSweep_EvenWhenNothingElseIsDue()
    {
        Seed(1);
        _control.State = new ScoringControlState("old-fingerprint0", 2, null, true, ChainHarness.Now);

        await Handler(_h.Repo).RunAsync(Ct);

        _h.Written.ShouldNotBeEmpty();
        _control.State.ShouldNotBeNull().Fingerprint.ShouldBe(Fingerprint);
        _control.State.Completed.ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-032/US-3/S1")]
    public async Task Daily_AiSwitchedOff_TheSweepStillRuns()
    {
        using var off = new ChainHarness(enabled: false);
        var control = new FakeScoringControlStore();
        var listing = AiListing.Create(ListingGuid(9));
        listing.ApplyState(1, AiListingStatus.Active, ChainHarness.Now.AddDays(-1), ListingKind.Lost, SpeciesKind.Dog, _date, new GeoPoint(54.7, 25.3), Enumerable.Repeat((byte)9, 32).ToArray());
        listing.SetEmbedding("embedding-1/t2", new float[ListingEmbedding.Dimensions], new byte[32], ChainHarness.Now);
        listing.EnsureWork();
        off.Repo.Seed(listing, 1);
        var sweep = new MatchRescoreSweep(control, off.Repo, off.Runner, off.Matcher, off.Projector, off.ErasureGuard, off.Embeddings.Object, Options.Create(off.Matching), Options.Create(off.Ai), off.Time, off.Metrics, _log);
        var handler = new DailyMaintenanceHandler(
            _marker.Object, _letters.Object, _tombstones.Object, off.Repo,
            new ReconcileListingHandler(Mock.Of<IListingStateReader>(), off.Repo, off.Repo, Mock.Of<IAiResultsWriter>(), _marker.Object, off.Runner, off.MatchRepo, off.Projector, off.EraserFor(Mock.Of<IAiResultsWriter>()), off.ErasureGuard, new FakeLogger<ReconcileListingHandler>()),
            off.Runner, off.Availability, off.Metrics, off.Time, _handlerLog, null, sweep);

        await handler.RunAsync(Ct);

        off.Written.ShouldNotBeEmpty();
        control.State.ShouldNotBeNull().Completed.ShouldBeTrue();
        off.Extractor.Verify(e => e.ExtractAsync(It.IsAny<ExtractionRequest>(), It.IsAny<CancellationToken>()), Times.Never);
    }
}
