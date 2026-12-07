using AiAnalysis.Application.Abstractions;
using AiAnalysis.Application.Maintenance;
using AiAnalysis.Application.Matching;
using AiAnalysis.Application.Reconcile;
using AiAnalysis.Domain;
using AiAnalysis.UnitTests.TestSupport;
using AIAnimalFind.Contracts.Ai;
using Microsoft.Extensions.Logging.Testing;
using Moq;

namespace AiAnalysis.UnitTests.Matching;

/// <summary>FEAT-017 T26: hiding and purging a listing removes its pairs and rewrites the documents of the counterparts.</summary>
public sealed class HideAndPurgeMatchingTests : IDisposable
{
    private static readonly string _name = ChainHarness.ListingId.ToString("N") + ".json";
    private static readonly Guid _counterpartId = Guid.Parse("22222222-2222-2222-2222-222222222222");

    private readonly ChainHarness _h = new();
    private readonly Mock<IListingStateReader> _reader = new();
    private readonly Mock<IAiResultsWriter> _results = new();
    private readonly Mock<IMaintenanceMarker> _marker = new();
    private readonly List<string> _journal = [];

    public HideAndPurgeMatchingTests()
    {
        _results.Setup(r => r.DeleteResultsAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .Callback<Guid, CancellationToken>((id, _) => _journal.Add($"delete-doc:{id}:{(_h.Repo.Listings.ContainsKey(id) ? "row-present" : "row-gone")}:{_h.MatchRepo.Pairs.Count} pairs"))
            .Returns(Task.CompletedTask);
        _marker.Setup(m => m.SetNextDueAsync(It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        _h.Results.Setup(r => r.WriteMatchesAsync(It.IsAny<ListingMatchesV1>(), It.IsAny<CancellationToken>()))
            .Callback<ListingMatchesV1, CancellationToken>((document, _) =>
            {
                _h.Written.Add(document);
                _journal.Add($"write-doc:{document.ListingId}");
            })
            .Returns(Task.CompletedTask);
    }

    public void Dispose() => _h.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private ReconcileListingHandler Handler() => new(_reader.Object, _h.Repo, _h.Repo, _results.Object, _marker.Object, _h.Runner, _h.MatchRepo, _h.Projector, _h.EraserFor(_results.Object), _h.ErasureGuard, new FakeLogger<ReconcileListingHandler>());

    private static ListingStateV1 Document(long version, string status) => new()
    {
        SchemaVersion = 1,
        ListingId = ChainHarness.ListingId,
        Version = version,
        ChangedAt = ChainHarness.Now,
        Status = status,
        StatusSince = ChainHarness.Now,
        ListingType = "Lost",
        Species = "Dog",
        OccurredOn = new DateOnly(2026, 10, 19),
        PublicLocation = new ListingStatePointV1(54.7, 25.3),
        AuthorRef = new string('a', 64),
        Photos = [new ListingStatePhotoV1(ChainHarness.PhotoId(1), 0, StateDocumentRules.PhotoBlobName(ChainHarness.ListingId, ChainHarness.PhotoId(1)))],
    };

    private void Serve(ListingStateV1 document) =>
        _reader.Setup(r => r.ReadAsync(_name, It.IsAny<CancellationToken>())).ReturnsAsync(new StateDocumentRead(StateReadStatus.Read, document));

    private (AiListing Own, AiListing Other) SeedPair()
    {
        var own = _h.SeedListing(1);
        var other = AiListing.Create(_counterpartId);
        other.ApplyState(1, AiListingStatus.Active, ChainHarness.Now.AddDays(-1), ListingKind.Found, SpeciesKind.Dog, new DateOnly(2026, 10, 19), new GeoPoint(54.7, 25.3), new byte[32]);
        other.SetEmbedding("embedding-1/t2", new float[ListingEmbedding.Dimensions], new byte[32], ChainHarness.Now);
        other.SetAnalysisState(AnalysisState.Analysed, ListingNotice.None);
        _h.Repo.Seed(other, 1);
        _h.MatchRepo.Seed(new MatchCandidate(own.ListingId, other.ListingId, 0.9m, 0.9m, 100, 0, 7, "embedding-1/t2", ChainHarness.Now));
        return (own, other);
    }

    [Theory]
    [Trait("AC", "FEAT-017/US-11/S1")]
    [InlineData("Closed")]
    [InlineData("Removed")]
    public async Task Hide_DeletesPairsAndRewritesCounterparts(string status)
    {
        SeedPair();
        Serve(Document(5, status));

        await Handler().HandleAsync(_name, Ct);

        _h.MatchRepo.Pairs.ShouldBeEmpty();
        var rewritten = _h.Written.ShouldHaveSingleItem();
        rewritten.ListingId.ShouldBe(_counterpartId);
        rewritten.Matches.ShouldBeEmpty();
        _journal.ShouldContain(entry => entry.StartsWith($"delete-doc:{ChainHarness.ListingId}:row-present", StringComparison.Ordinal));
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-11/S1")]
    public async Task Hide_NoPairs_NoRewrites()
    {
        _h.SeedListing(1);
        Serve(Document(5, "Closed"));

        await Handler().HandleAsync(_name, Ct);

        _h.Written.ShouldBeEmpty();
        _h.MatchRepo.ProjectionRequests.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-11/S1")]
    public async Task Purge_Tombstone_DeletesPairsThenListingThenDocumentThenRewrites()
    {
        SeedPair();
        Serve(new ListingStateV1 { SchemaVersion = 1, ListingId = ChainHarness.ListingId, Version = 9, ChangedAt = ChainHarness.Now, Status = "Deleted" });

        await Handler().HandleAsync(_name, Ct);

        _h.Repo.Listings.ContainsKey(ChainHarness.ListingId).ShouldBeFalse();
        _journal[0].ShouldBe($"delete-doc:{ChainHarness.ListingId}:row-gone:0 pairs");
        _journal[1].ShouldBe($"write-doc:{_counterpartId}");
        _h.MatchRepo.Journal.ShouldBe([$"delete-pairs:{ChainHarness.ListingId}"]);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-11/S1")]
    public async Task Purge_DailyRun_SameAsTombstone()
    {
        var (own, _) = SeedPair();
        own.ApplyState(5, AiListingStatus.Closed, ChainHarness.Now.AddDays(-31), own.ListingType, own.Species, own.OccurredOn, own.Location, own.AuthorRef);
        var handler = new DailyMaintenanceHandler(
            Mock.Of<IMaintenanceMarker>(m => m.GetNextDueAsync(It.IsAny<CancellationToken>()) == Task.FromResult<DateTimeOffset?>(ChainHarness.Now.AddHours(-1))),
            Mock.Of<IDeadLetterReader>(l => l.ListAsync(It.IsAny<CancellationToken>()) == Task.FromResult<IReadOnlyList<DeadLetter>>(new List<DeadLetter>())),
            Mock.Of<IErasureTombstoneLister>(l => l.ListAsync(It.IsAny<CancellationToken>()) == Task.FromResult(new ErasureTombstoneList(new List<string>(), false))),
            _h.Repo,
            Handler(),
            _h.Runner,
            _h.Availability,
            _h.Metrics,
            _h.Time,
            new FakeLogger<DailyMaintenanceHandler>());

        await handler.RunAsync(Ct);

        _h.Repo.Listings.ContainsKey(ChainHarness.ListingId).ShouldBeFalse();
        _h.MatchRepo.Pairs.ShouldBeEmpty();
        _h.Written.ShouldContain(d => d.ListingId == _counterpartId && d.Matches.Count == 0);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-11/S1")]
    public async Task Purge_CounterpartRewriteFails_ListingStillDeleted()
    {
        SeedPair();
        Serve(new ListingStateV1 { SchemaVersion = 1, ListingId = ChainHarness.ListingId, Version = 9, ChangedAt = ChainHarness.Now, Status = "Deleted" });
        _h.Results.Setup(r => r.WriteMatchesAsync(It.IsAny<ListingMatchesV1>(), It.IsAny<CancellationToken>())).ThrowsAsync(new TimeoutException("blob"));

        await Should.ThrowAsync<TimeoutException>(() => Handler().HandleAsync(_name, Ct));

        _h.Repo.Listings.ContainsKey(ChainHarness.ListingId).ShouldBeFalse();
        _h.MatchRepo.Pairs.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-8/S7")]
    public async Task Reopen_AfterHide_MatchesAgain()
    {
        var (own, other) = SeedPair();
        Serve(Document(5, "Closed"));
        await Handler().HandleAsync(_name, Ct);
        _h.MatchRepo.Pairs.ShouldBeEmpty();

        Serve(Document(6, "Active"));
        _h.MatchQuery.Rows.Add(new MatchCandidateRow(other.ListingId, new DateOnly(2026, 10, 19), 0.1, 400));
        await Handler().HandleAsync(_name, Ct);

        own.Status.ShouldBe(AiListingStatus.Active);
        _h.MatchRepo.Pairs.ShouldHaveSingleItem().CounterpartOf(own.ListingId).ShouldBe(other.ListingId);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-8/S7")]
    public async Task OutOfOrderOlderDocument_DoesNotRestorePairs()
    {
        SeedPair();
        Serve(Document(5, "Closed"));
        await Handler().HandleAsync(_name, Ct);

        Serve(Document(3, "Active"));
        await Handler().HandleAsync(_name, Ct);

        _h.MatchRepo.Pairs.ShouldBeEmpty();
        _h.MatchQuery.Requests.ShouldBeEmpty();
    }
}
