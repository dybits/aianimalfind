using AiAnalysis.Application.Abstractions;
using AiAnalysis.Application.Matching;
using AiAnalysis.Domain;
using AiAnalysis.UnitTests.TestSupport;

namespace AiAnalysis.UnitTests.Matching;

/// <summary>FEAT-017 QA: the threshold is inclusive ("pairs >= 0.50") and the weights really move the stored score.</summary>
public sealed class MatchThresholdQaTests : IDisposable
{
    private static readonly DateOnly _date = new(2026, 10, 19);

    private readonly ChainHarness _h = new();

    public void Dispose() => _h.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private (AiListing Own, AiListing Other) Seed()
    {
        var own = _h.SeedListing(1);
        own.SetEmbedding("embedding-1/t2", new float[ListingEmbedding.Dimensions], new byte[32], ChainHarness.Now);
        var other = AiListing.Create(Guid.NewGuid());
        other.ApplyState(1, AiListingStatus.Active, ChainHarness.Now.AddDays(-1), ListingKind.Found, SpeciesKind.Dog, _date, new GeoPoint(54.7, 25.3), Enumerable.Repeat((byte)9, 32).ToArray());
        other.SetEmbedding("embedding-1/t2", new float[ListingEmbedding.Dimensions], new byte[32], ChainHarness.Now);
        other.SetAnalysisState(AnalysisState.Analysed, ListingNotice.None);
        _h.Repo.Seed(other, 1);
        return (own, other);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-8/S3")]
    public async Task Run_ScoreExactlyAtTheThreshold_IsStored_OneEpsilonAbove_IsNot()
    {
        var (own, other) = Seed();
        var row = new MatchCandidateRow(other.ListingId, _date.AddDays(3), 0.55, 12_000);
        var days = row.OccurredOn.DayNumber - own.OccurredOn.DayNumber;
        var score = HybridScorer.Score(row.CosineDistance, row.DistanceMetres, days, _h.Matching).Score;
        _h.MatchQuery.Rows.Add(row);

        _h.Matching.StoredMinScore = Math.BitIncrement(score);
        (await _h.Matcher.RunAsync(own, Ct)).Stored.ShouldBe(0);
        _h.MatchRepo.Pairs.ShouldBeEmpty();

        _h.Matching.StoredMinScore = score;
        (await _h.Matcher.RunAsync(own, Ct)).Stored.ShouldBe(1);
        _h.MatchRepo.Pairs.ShouldHaveSingleItem();
    }
}
