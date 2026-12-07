using AiAnalysis.Application.Abstractions;
using AiAnalysis.Application.Reconcile;
using AiAnalysis.Domain;
using AiAnalysis.UnitTests.TestSupport;
using AIAnimalFind.Contracts.Ai;
using Microsoft.Extensions.Logging.Testing;
using Moq;

namespace AiAnalysis.UnitTests.Application;

/// <summary>
/// The purge tombstone on the AI side (FEAT-028, ADR-0039): Main deleted the listing for good, so every AI datum goes, every counterpart document is rewritten, the tombstone blob is
/// removed last - and the author's AI call counters stay, so deleting listings can never reset the per-author call limit. The account erasure is unchanged.
/// </summary>
public sealed class PurgeTombstoneReconcileTests : IDisposable
{
    private static readonly string _name = ChainHarness.ListingId.ToString("N") + ".json";
    private static readonly Guid _counterpartId = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private const string Etag = "\"0x8DBPURGED\"";

    private readonly ChainHarness _h = new();
    private readonly Mock<IListingStateReader> _reader = new();
    private readonly Mock<IAiResultsWriter> _results = new();
    private readonly Mock<IMaintenanceMarker> _marker = new();
    private readonly List<string> _journal = [];
    private readonly FakeLogger<ReconcileListingHandler> _handlerLogger = new();

    public PurgeTombstoneReconcileTests()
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

    private static string AuthorKey(byte author) => Convert.ToHexString(Enumerable.Repeat(author, 32).ToArray());

    private ReconcileListingHandler Handler() =>
        new(_reader.Object, _h.Repo, _h.Repo, _results.Object, _marker.Object, _h.Runner, _h.MatchRepo, _h.Projector, _h.EraserFor(_results.Object), _h.ErasureGuard, _handlerLogger);

    private static ListingStateV1 Tombstone(long version) => new()
    {
        SchemaVersion = 1,
        ListingId = ChainHarness.ListingId,
        Version = version,
        ChangedAt = ChainHarness.Now,
        Status = "Deleted",
    };

    private void Serve(long version) =>
        _reader.Setup(r => r.ReadAsync(_name, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new StateDocumentRead(StateReadStatus.Read, Tombstone(version), Etag));

    private void SeedCounterpartPair()
    {
        var other = AiListing.Create(_counterpartId);
        other.ApplyState(1, AiListingStatus.Active, ChainHarness.Now.AddDays(-1), ListingKind.Found, SpeciesKind.Dog, new DateOnly(2026, 10, 19), new GeoPoint(54.7, 25.3), new byte[32]);
        other.SetEmbedding("embedding-1/t2", new float[ListingEmbedding.Dimensions], new byte[32], ChainHarness.Now);
        other.SetAnalysisState(AnalysisState.Analysed, ListingNotice.None);
        _h.Repo.Seed(other, 1);
        _h.MatchRepo.Seed(new MatchCandidate(ChainHarness.ListingId, _counterpartId, 0.9m, 0.9m, 100, 0, 7, "embedding-1/t2", ChainHarness.Now));
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-1/S1")]
    public async Task PurgeTombstone_PurgesTheRowPairsAndResults_RewritesTheCounterpart_AndDeletesTheTombstoneLast()
    {
        _h.SeedListing(2, author: 7);
        SeedCounterpartPair();
        Serve(ListingStateV1.PurgedVersion);

        await Handler().HandleAsync(_name, Ct);

        _h.Repo.Listings.ContainsKey(ChainHarness.ListingId).ShouldBeFalse();
        _h.MatchRepo.Pairs.ShouldBeEmpty();
        _journal.ShouldBe(["delete-results:own:row-present", $"write-doc:{_counterpartId:N}", "delete-tombstone"]);
        _h.RemovedTombstones.ShouldBe([(_name, Etag)]);
        _h.Written.ShouldHaveSingleItem().Matches.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-1/S1")]
    public async Task PurgeTombstone_KeepsTheAuthorsCallCounters_SoDeletingCannotResetTheLimit()
    {
        var listing = _h.SeedListing(1, author: 7);
        _h.Repo.AuthorCalls.Add((Convert.ToHexString(listing.AuthorRef), ChainHarness.Now));
        Serve(ListingStateV1.PurgedVersion);

        await Handler().HandleAsync(_name, Ct);

        _h.Repo.AuthorCallDeletes.ShouldBeEmpty();
        _h.Repo.AuthorCalls.ShouldHaveSingleItem().Author.ShouldBe(AuthorKey(7));
        _h.Repo.Listings.ShouldBeEmpty();
        _h.RemovedTombstones.ShouldBe([(_name, Etag)]);
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-1/S1")]
    public async Task ErasureTombstone_StillDeletesTheAuthorsCallCounters()
    {
        var listing = _h.SeedListing(1, author: 7);
        _h.Repo.AuthorCalls.Add((Convert.ToHexString(listing.AuthorRef), ChainHarness.Now));
        Serve(ListingStateV1.ErasedVersion);

        await Handler().HandleAsync(_name, Ct);

        _h.Repo.AuthorCallDeletes.ShouldBe([AuthorKey(7)]);
        _h.Repo.AuthorCalls.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-1/S1")]
    public async Task PurgeTombstone_WhenTheSoftDeleteAlreadyPurgedTheRow_ResultsAndTombstoneStillGo()
    {
        Serve(ListingStateV1.PurgedVersion);

        await Handler().HandleAsync(_name, Ct);

        _journal.ShouldBe(["delete-results:own:row-gone", "delete-tombstone"]);
        _h.Repo.AuthorCallDeletes.ShouldBeEmpty();
        _h.RemovedTombstones.ShouldBe([(_name, Etag)]);
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-1/S5")]
    public async Task PurgeTombstone_RedeliveryIsIdempotent()
    {
        _h.SeedListing(1);
        Serve(ListingStateV1.PurgedVersion);
        var handler = Handler();

        await handler.HandleAsync(_name, Ct);
        await Should.NotThrowAsync(() => handler.HandleAsync(_name, Ct));

        _h.RemovedTombstones.Count.ShouldBe(2);
        _h.Repo.Listings.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-1/S5")]
    public async Task PurgeTombstone_StepFails_ThrowsAndNeverDeletesTheTombstone_SoTheRetryOrTheDailySweepFinishesIt()
    {
        _h.SeedListing(1);
        Serve(ListingStateV1.PurgedVersion);
        _results.Setup(r => r.DeleteResultsAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ThrowsAsync(new InvalidOperationException("secret detail"));

        await Should.ThrowAsync<InvalidOperationException>(() => Handler().HandleAsync(_name, Ct));

        _h.StateRemover.Verify(r => r.DeleteIfUnchangedAsync(It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Never);
        _h.EraserLogger.Collector.GetSnapshot().Single(record => record.Id.Id == 9211).Message.ShouldNotContain("secret");
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-1/S5")]
    public async Task PurgeTombstone_Forbidden_KeepsThePurge_AndDoesNotThrow()
    {
        _h.SeedListing(1);
        Serve(ListingStateV1.PurgedVersion);
        _h.StateRemover.Setup(r => r.DeleteIfUnchangedAsync(It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync(StateDeleteResult.Forbidden);

        await Should.NotThrowAsync(() => Handler().HandleAsync(_name, Ct));

        _h.Repo.Listings.ShouldBeEmpty();
        _h.EraserLogger.Collector.GetSnapshot().ShouldContain(record => record.Id.Id == 9212);
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-1/S1")]
    public async Task OrdinaryDeletedDocument_JustBelowThePurgeVersion_KeepsThePurgeOnlyBehaviour()
    {
        _h.SeedListing(1, author: 7);
        Serve(ListingStateV1.PurgedVersion - 1);

        await Handler().HandleAsync(_name, Ct);

        _h.Repo.Listings.ShouldBeEmpty();
        _h.Repo.AuthorCallDeletes.ShouldBeEmpty();
        _h.StateRemover.Verify(r => r.DeleteIfUnchangedAsync(It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-1/S5")]
    public async Task Metric_CarriesTheScope_ListingForAPurge_AccountForAnErasure()
    {
        _h.SeedListing(1);
        using var counter = new Microsoft.Extensions.Diagnostics.Metrics.Testing.MetricCollector<long>(_h.Meters, "AIAnimalFind.AiAnalysis", "ai.erasure.purged");
        Serve(ListingStateV1.PurgedVersion);
        await Handler().HandleAsync(_name, Ct);
        Serve(ListingStateV1.ErasedVersion);
        await Handler().HandleAsync(_name, Ct);

        counter.GetMeasurementSnapshot().Select(m => (string)m.Tags["scope"]!).ShouldBe(["listing", "account"]);
    }

    // ---- the late-result guard ----

    [Fact]
    [Trait("AC", "FEAT-028/US-1/S1")]
    public async Task Guard_StateBlobIsThePurgeTombstone_FinishesThePurgeWithTheTombstone_AndKeepsTheCounters()
    {
        var listing = _h.SeedListing(1, author: 7);
        _h.Repo.AuthorCalls.Add((Convert.ToHexString(listing.AuthorRef), ChainHarness.Now));
        _h.StateReader.Setup(r => r.GetStateAsync(_name, It.IsAny<CancellationToken>())).ReturnsAsync(StateExistence.Purged);

        await _h.ErasureGuard.EnsureNotErasedAsync(ChainHarness.ListingId, [], Ct);

        _h.Repo.Listings.ShouldBeEmpty();
        _h.RemovedTombstones.ShouldBe([(_name, null)]);
        _h.Repo.AuthorCallDeletes.ShouldBeEmpty();
        _h.Repo.AuthorCalls.ShouldHaveSingleItem();
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-1/S5")]
    public async Task Guard_StateBlobMissingAfterAFinishedPurge_PurgesTheLateRowsAgain_WithoutDeletingTheBlob()
    {
        _h.SeedListing(1);
        _h.StateReader.Setup(r => r.GetStateAsync(_name, It.IsAny<CancellationToken>())).ReturnsAsync(StateExistence.Missing);

        await _h.ErasureGuard.EnsureNotErasedAsync(ChainHarness.ListingId, [], Ct);

        _h.Repo.Listings.ShouldBeEmpty();
        _h.StateRemover.Verify(r => r.DeleteIfUnchangedAsync(It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Never);
    }
}
