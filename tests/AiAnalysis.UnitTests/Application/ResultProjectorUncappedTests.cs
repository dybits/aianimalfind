using AiAnalysis.Domain;
using AiAnalysis.UnitTests.TestSupport;

namespace AiAnalysis.UnitTests.Application;

/// <summary>The uncapped counterpart rewrite of an account erasure (FEAT-026, BR-4) next to the capped one of every other path.</summary>
public sealed class ResultProjectorUncappedTests : IDisposable
{
    private readonly ChainHarness _h = new();

    public void Dispose() => _h.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private List<Guid> SeedActive(int count, AiListingStatus status = AiListingStatus.Active)
    {
        var ids = Enumerable.Range(0, count).Select(n => new Guid(n + 1, 0, 0, [0, 0, 0, 0, 0, 0, 0, 2])).ToList();
        foreach (var id in ids)
        {
            var listing = AiListing.Create(id);
            listing.ApplyState(1, status, ChainHarness.Now.AddDays(-1), ListingKind.Found, SpeciesKind.Dog, new DateOnly(2026, 10, 19), new GeoPoint(54.7, 25.3), new byte[32]);
            if (status != AiListingStatus.Active)
            {
                listing.ApplyState(2, status, ChainHarness.Now.AddDays(-1), ListingKind.Found, SpeciesKind.Dog, new DateOnly(2026, 10, 19), new GeoPoint(54.7, 25.3), new byte[32]);
            }

            _h.Repo.Seed(listing, 1);
        }

        return ids;
    }

    [Theory]
    [InlineData(101)]
    [InlineData(250)]
    [Trait("AC", "FEAT-026/BR-4")]
    public async Task Uncapped_RewritesEveryCounterpart_InChunksOfTheCap(int count)
    {
        var ids = SeedActive(count);
        _h.Matching.MaxCounterpartRewrites.ShouldBe(100);

        await _h.Projector.WriteCounterpartsUncappedAsync(ids, Ct);

        _h.Written.Select(d => d.ListingId).ShouldBe(ids, ignoreOrder: true);
        _h.MatchRepo.ProjectionRequests.Count.ShouldBe(count);
        _h.ProjectorLogger.Collector.GetSnapshot().ShouldNotContain(record => record.Id.Id == 9203);
    }

    [Fact]
    [Trait("AC", "FEAT-026/BR-4")]
    public async Task Uncapped_DuplicatesAreRewrittenOnce_AndEmptyInputDoesNothing()
    {
        var ids = SeedActive(3);

        await _h.Projector.WriteCounterpartsUncappedAsync([.. ids, .. ids], Ct);
        await _h.Projector.WriteCounterpartsUncappedAsync([], Ct);

        _h.Written.Count.ShouldBe(3);
    }

    [Fact]
    [Trait("AC", "FEAT-026/US-2/S1")]
    public async Task Uncapped_SkipsListingsThatAreNotActiveOrHaveNoRow()
    {
        var closed = SeedActive(2, AiListingStatus.Closed);
        var active = SeedActive(1).Single();
        var unknown = Guid.Parse("99999999-9999-9999-9999-999999999999");

        await _h.Projector.WriteCounterpartsUncappedAsync([.. closed, active, unknown], Ct);

        _h.Written.Select(d => d.ListingId).ShouldBe([active]);
    }

    [Fact]
    [Trait("AC", "FEAT-026/BR-9")]
    public async Task Capped_StillStopsAtTheCapAndLogsIt()
    {
        var ids = SeedActive(250);

        await _h.Projector.WriteCounterpartsAsync(ids, Ct);

        _h.Written.Count.ShouldBe(_h.Matching.MaxCounterpartRewrites);
        _h.ProjectorLogger.Collector.GetSnapshot().ShouldContain(record => record.Id.Id == 9203);
    }
}
