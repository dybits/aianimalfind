using AiAnalysis.Application.Abstractions;
using AiAnalysis.Application.Observability;
using AiAnalysis.Application.Reconcile;
using AiAnalysis.Domain;
using AiAnalysis.UnitTests.TestSupport;
using AIAnimalFind.Contracts.Ai;
using Microsoft.Extensions.Diagnostics.Metrics.Testing;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Moq;

namespace AiAnalysis.UnitTests.Application;

/// <summary>QA edge cases for FEAT-026: an account with listings of every status, a counterpart shared by several erased listings, redelivery after completion, metrics of the 403 path, failure at each step then success.</summary>
public sealed class ErasureQaEdgeTests : IDisposable
{
    private const string Etag = "\"0x8DBQA\"";
    private static readonly Guid _counterpart = Guid.Parse("99999999-9999-9999-9999-999999999999");
    private static readonly Guid _unrelated = Guid.Parse("88888888-8888-8888-8888-888888888888");

    private readonly ChainHarness _h = new();
    private readonly Mock<IListingStateReader> _reader = new();
    private readonly Mock<IAiResultsWriter> _results = new();
    private readonly FakeLogger<ReconcileListingHandler> _logger = new();

    public ErasureQaEdgeTests()
    {
        _results.Setup(r => r.DeleteResultsAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        _h.Results.Setup(r => r.WriteMatchesAsync(It.IsAny<ListingMatchesV1>(), It.IsAny<CancellationToken>()))
            .Callback<ListingMatchesV1, CancellationToken>((d, _) => _h.Written.Add(d)).Returns(Task.CompletedTask);
        _h.StateRemover.Setup(r => r.DeleteIfUnchangedAsync(It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .Callback<string, string?, CancellationToken>((n, e, _) => _h.RemovedTombstones.Add((n, e)))
            .ReturnsAsync(StateDeleteResult.Deleted);
    }

    public void Dispose() => _h.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private ReconcileListingHandler Handler() =>
        new(_reader.Object, _h.Repo, _h.Repo, _results.Object, Mock.Of<IMaintenanceMarker>(), _h.Runner, _h.MatchRepo, _h.Projector, _h.EraserFor(_results.Object), _h.ErasureGuard, _logger);

    private static Guid Id(int n) => new(n, 0, 0, [0, 0, 0, 0, 0, 0, 0, 1]);

    private static string Name(Guid id) => id.ToString("N") + ".json";

    private static StateDocumentRead ErasedRead(Guid id) => new(StateReadStatus.Read,
        new ListingStateV1 { SchemaVersion = 1, ListingId = id, Version = ListingStateV1.ErasedVersion, ChangedAt = ChainHarness.Now, Status = "Deleted" }, Etag);

    private static AiListing Build(Guid id, AiListingStatus status, byte author)
    {
        var listing = AiListing.Create(id);
        listing.ApplyState(1, status, ChainHarness.Now.AddDays(-1), ListingKind.Lost, SpeciesKind.Dog, new DateOnly(2026, 10, 19), new GeoPoint(54.7, 25.3), Enumerable.Repeat(author, 32).ToArray());
        listing.SetEmbedding("embedding-1/t2", new float[ListingEmbedding.Dimensions], new byte[32], ChainHarness.Now);
        listing.SetAnalysisState(AnalysisState.Analysed, ListingNotice.None);
        return listing;
    }

    private static MatchCandidate Pair(Guid a, Guid b) => new(a, b, 0.9m, 0.9m, 100, 0, 7, "embedding-1/t2", ChainHarness.Now);

    [Fact]
    [Trait("AC", "FEAT-026/US-1/S1")]
    [Trait("AC", "FEAT-026/US-2/S1")]
    [Trait("AC", "FEAT-026/BR-1")]
    [Trait("AC", "FEAT-026/BR-3")]
    public async Task Erasure_AccountWithActiveClosedRemovedAndNeverAnalysedListings_LeavesNoRowPairOrIdBehind()
    {
        Guid[] erased = [Id(1), Id(2), Id(3), Id(4)];
        _h.Repo.Seed(Build(erased[0], AiListingStatus.Active, 7), 1);
        _h.Repo.Seed(Build(erased[1], AiListingStatus.Closed, 7), 1);
        _h.Repo.Seed(Build(erased[2], AiListingStatus.Removed, 7), 1);
        _h.Repo.Seed(Build(_counterpart, AiListingStatus.Active, 9), 1);
        _h.Repo.Seed(Build(_unrelated, AiListingStatus.Active, 9), 1);
        foreach (var id in erased[..3])
        {
            _h.MatchRepo.Seed(Pair(id, _counterpart));
        }

        _h.MatchRepo.Seed(Pair(_counterpart, _unrelated));
        foreach (var id in erased)
        {
            _reader.Setup(r => r.ReadAsync(Name(id), It.IsAny<CancellationToken>())).ReturnsAsync(ErasedRead(id));
        }

        var handler = Handler();
        foreach (var id in erased)
        {
            await handler.HandleAsync(Name(id), Ct);
        }

        _h.Repo.Listings.Keys.OrderBy(k => k).ShouldBe(new[] { _counterpart, _unrelated }.OrderBy(k => k));
        _h.MatchRepo.Pairs.Count.ShouldBe(1, "only the pair of the two other listings survives");
        _h.RemovedTombstones.Select(t => t.Name).ShouldBe(erased.Select(Name), ignoreOrder: true);
        var last = _h.Written.Last(d => d.ListingId == _counterpart);
        last.Matches.Select(m => m.CounterpartListingId).ShouldBe([_unrelated], "the unrelated candidate stays, the three erased ids are gone");
    }

    [Fact]
    [Trait("AC", "FEAT-026/US-1/S4")]
    public async Task Erasure_RedeliveredAfterCompletionWhenTheBlobIsGone_IsIgnoredWithoutAnyErrorLog()
    {
        _reader.Setup(r => r.ReadAsync(Name(Id(1)), It.IsAny<CancellationToken>())).ReturnsAsync(new StateDocumentRead(StateReadStatus.NotFound, null, null));

        await Should.NotThrowAsync(() => Handler().HandleAsync(Name(Id(1)), Ct));

        _h.RemovedTombstones.ShouldBeEmpty();
        _h.EraserLogger.Collector.GetSnapshot().ShouldNotContain(r => r.Level >= LogLevel.Error);
        _logger.Collector.GetSnapshot().ShouldNotContain(r => r.Level >= LogLevel.Error);
    }

    [Fact]
    [Trait("AC", "FEAT-026/US-4/S2")]
    public async Task Erasure_ForbiddenDelete_CountsTheFailureWithReasonForbidden()
    {
        _h.Repo.Seed(Build(Id(1), AiListingStatus.Active, 7), 1);
        _reader.Setup(r => r.ReadAsync(Name(Id(1)), It.IsAny<CancellationToken>())).ReturnsAsync(ErasedRead(Id(1)));
        _h.StateRemover.Setup(r => r.DeleteIfUnchangedAsync(It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync(StateDeleteResult.Forbidden);
        using var failed = new MetricCollector<long>(_h.MeterFactory, AiMetrics.MeterName, "ai.erasure.failed");

        await Handler().HandleAsync(Name(Id(1)), Ct);

        var point = failed.GetMeasurementSnapshot().ShouldHaveSingleItem();
        point.Value.ShouldBe(1);
        point.Tags["reason"].ShouldBe("forbidden");
    }

    [Theory]
    [InlineData("results")]
    [InlineData("write")]
    [InlineData("tombstone")]
    [Trait("AC", "FEAT-026/US-4/S1")]
    public async Task Erasure_FailureAtOneStepThenSuccess_EndsCleanAndKeepsTheTombstoneUntilTheEnd(string failingStep)
    {
        var id = Id(1);
        _h.Repo.Seed(Build(id, AiListingStatus.Active, 7), 1);
        _h.Repo.Seed(Build(_counterpart, AiListingStatus.Active, 9), 1);
        _h.MatchRepo.Seed(Pair(id, _counterpart));
        var failuresLeft = 1;
        _results.Setup(r => r.DeleteResultsAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .Returns(() => failingStep == "results" && failuresLeft-- > 0 ? Task.FromException(new TimeoutException()) : Task.CompletedTask);
        _h.Results.Setup(r => r.WriteMatchesAsync(It.IsAny<ListingMatchesV1>(), It.IsAny<CancellationToken>()))
            .Returns(() => failingStep == "write" && failuresLeft-- > 0 ? Task.FromException(new TimeoutException()) : Task.CompletedTask);
        _h.StateRemover.Setup(r => r.DeleteIfUnchangedAsync(It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .Returns(() => failingStep == "tombstone" && failuresLeft-- > 0 ? Task.FromException<StateDeleteResult>(new TimeoutException()) : Task.FromResult(StateDeleteResult.Deleted));
        _reader.Setup(r => r.ReadAsync(Name(id), It.IsAny<CancellationToken>())).ReturnsAsync(ErasedRead(id));
        var handler = Handler();

        await Should.ThrowAsync<TimeoutException>(() => handler.HandleAsync(Name(id), Ct));
        await handler.HandleAsync(Name(id), Ct);

        _h.Repo.Listings.ContainsKey(id).ShouldBeFalse();
        _h.MatchRepo.Pairs.ShouldBeEmpty();
        _h.StateRemover.Verify(r => r.DeleteIfUnchangedAsync(Name(id), Etag, It.IsAny<CancellationToken>()), failingStep == "tombstone" ? Times.Exactly(2) : Times.Once());
    }
}
