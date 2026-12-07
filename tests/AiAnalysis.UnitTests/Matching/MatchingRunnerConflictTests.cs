using AiAnalysis.Application.Matching;
using AiAnalysis.Domain;
using AiAnalysis.UnitTests.TestSupport;
using AIAnimalFind.Contracts.Ai;

namespace AiAnalysis.UnitTests.Matching;

/// <summary>FEAT-032 T5: the runner applies the trait-conflict factor after the SQL search and says why.</summary>
public sealed class MatchingRunnerConflictTests : IDisposable
{
    private static readonly DateOnly _date = new(2026, 10, 19);

    private readonly ChainHarness _h = new();

    public void Dispose() => _h.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static ConflictTraits Traits(string colour, double colourConfidence, AnimalSize size, double sizeConfidence = 0.9, params ColourTrait[] more) =>
        new(size, sizeConfidence, [new ColourTrait(colour, colourConfidence), .. more]);

    private AiListing Own(ListingKind kind = ListingKind.Lost)
    {
        var listing = _h.SeedListing(1);
        if (kind == ListingKind.Found)
        {
            listing.ApplyState(2, AiListingStatus.Active, listing.StatusSince, ListingKind.Found, listing.Species, listing.OccurredOn, listing.Location, listing.AuthorRef);
        }

        listing.SetEmbedding("embedding-1/t2", new float[ListingEmbedding.Dimensions], new byte[32], ChainHarness.Now);
        return listing;
    }

    private AiListing Counterpart(ListingKind kind = ListingKind.Found)
    {
        var listing = AiListing.Create(Guid.NewGuid());
        listing.ApplyState(1, AiListingStatus.Active, ChainHarness.Now.AddDays(-1), kind, SpeciesKind.Dog, _date, new GeoPoint(54.7, 25.3), Enumerable.Repeat((byte)9, 32).ToArray());
        listing.SetEmbedding("embedding-1/t2", new float[ListingEmbedding.Dimensions], new byte[32], ChainHarness.Now);
        listing.SetAnalysisState(AnalysisState.Analysed, ListingNotice.None);
        _h.Repo.Seed(listing, 1);
        return listing;
    }

    private static MatchCandidateRow Row(Guid id, double distance = 0.05) => new(id, _date, distance, 500);

    [Fact]
    [Trait("AC", "FEAT-032/US-2/S1")]
    public async Task ColourConflict_LowersTheScore_AddsTheReason_AndKeepsSimilarityUnpenalised()
    {
        var own = Own();
        var other = Counterpart();
        _h.MatchQuery.Rows.Add(Row(other.ListingId));
        var plain = HybridScorer.Score(0.05, 500, 0, _h.Matching);
        _h.TraitSource.Traits[own.ListingId] = Traits("white", 0.97, AnimalSize.Medium);
        _h.TraitSource.Traits[other.ListingId] = Traits("reddish brown", 0.85, AnimalSize.Medium);

        var run = await _h.Matcher.RunAsync(own, Ct);

        var pair = _h.MatchRepo.Pairs.ShouldHaveSingleItem();
        pair.Score.ShouldBe((decimal)Math.Round(plain.Score * 0.5, 3, MidpointRounding.AwayFromZero));
        pair.Similarity.ShouldBe(Math.Round((decimal)plain.Similarity, 3));
        var reasons = ReasonCodes.FromMask(pair.ReasonMask);
        reasons.ShouldContain(MatchReasonCodes.DifferentColour);
        reasons.ShouldNotContain(MatchReasonCodes.SimilarAppearance);
        reasons.ShouldNotContain(MatchReasonCodes.VerySimilarAppearance);
        run.Penalised.ShouldBe(1);
        _h.TraitSource.Requests.Single().ShouldBe([own.ListingId, other.ListingId], ignoreOrder: true);
    }

    [Fact]
    [Trait("AC", "FEAT-032/US-2/S2")]
    public async Task SizeConflict_AppliesTheSizeFactor_AndBothConflictsMultiply()
    {
        var own = Own();
        var size = Counterpart();
        var both = Counterpart();
        _h.MatchQuery.Rows.Add(Row(size.ListingId));
        _h.MatchQuery.Rows.Add(Row(both.ListingId));
        var plain = HybridScorer.Score(0.05, 500, 0, _h.Matching).Score;
        _h.TraitSource.Traits[own.ListingId] = Traits("white", 0.95, AnimalSize.Small);
        _h.TraitSource.Traits[size.ListingId] = Traits("white", 0.95, AnimalSize.Large);
        _h.TraitSource.Traits[both.ListingId] = Traits("black", 0.95, AnimalSize.Large);

        await _h.Matcher.RunAsync(own, Ct);

        var bySize = _h.MatchRepo.Pairs.Single(pair => pair.FoundListingId == size.ListingId);
        var byBoth = _h.MatchRepo.Pairs.Single(pair => pair.FoundListingId == both.ListingId);
        bySize.Score.ShouldBe((decimal)Math.Round(plain * 0.7, 3, MidpointRounding.AwayFromZero));
        byBoth.Score.ShouldBe((decimal)Math.Round(plain * 0.35, 3, MidpointRounding.AwayFromZero));
        ReasonCodes.FromMask(bySize.ReasonMask).ShouldContain(MatchReasonCodes.DifferentSize);
        ReasonCodes.FromMask(byBoth.ReasonMask).ShouldContain(MatchReasonCodes.DifferentSize);
        ReasonCodes.FromMask(byBoth.ReasonMask).ShouldContain(MatchReasonCodes.DifferentColour);
    }

    [Fact]
    [Trait("AC", "FEAT-032/US-2/S6")]
    public async Task MissingTraits_GiveNoPenalty()
    {
        var own = Own();
        var other = Counterpart();
        _h.MatchQuery.Rows.Add(Row(other.ListingId));
        _h.TraitSource.Traits[own.ListingId] = Traits("white", 0.97, AnimalSize.Small);

        var run = await _h.Matcher.RunAsync(own, Ct);

        var pair = _h.MatchRepo.Pairs.ShouldHaveSingleItem();
        pair.Score.ShouldBe((decimal)HybridScorer.Score(0.05, 500, 0, _h.Matching).Score);
        run.Penalised.ShouldBe(0);
        ReasonCodes.FromMask(pair.ReasonMask).ShouldNotContain(MatchReasonCodes.DifferentColour);
    }

    [Fact]
    [Trait("AC", "FEAT-032/US-1/S3")]
    public async Task ReportedPairTraits_RaiseNoConflict()
    {
        var own = Own();
        var other = Counterpart();
        _h.MatchQuery.Rows.Add(Row(other.ListingId));
        _h.TraitSource.Traits[own.ListingId] = Traits("white", 0.97, AnimalSize.Small);
        _h.TraitSource.Traits[other.ListingId] = Traits("reddish brown", 0.85, AnimalSize.Medium, 0.9, new ColourTrait("white", 0.7), new ColourTrait("tan", 0.5));

        var run = await _h.Matcher.RunAsync(own, Ct);

        run.Penalised.ShouldBe(0);
    }

    [Fact]
    [Trait("AC", "FEAT-032/US-2/S8")]
    public async Task LostAndFoundRuns_GiveTheSameScoreAndReasons()
    {
        var lost = Own();
        var found = Counterpart();
        _h.MatchQuery.Rows.Add(Row(found.ListingId));
        _h.TraitSource.Traits[lost.ListingId] = Traits("white", 0.95, AnimalSize.Small);
        _h.TraitSource.Traits[found.ListingId] = Traits("black", 0.95, AnimalSize.Large);
        await _h.Matcher.RunAsync(lost, Ct);
        var fromLost = _h.MatchRepo.Pairs.Single();

        _h.MatchQuery.Rows.Clear();
        _h.MatchQuery.Rows.Add(Row(lost.ListingId));
        await _h.Matcher.RunAsync(found, Ct);
        var fromFound = _h.MatchRepo.Pairs.Single();

        (fromFound.Score, fromFound.ReasonMask, fromFound.Similarity).ShouldBe((fromLost.Score, fromLost.ReasonMask, fromLost.Similarity));
    }

    [Fact]
    [Trait("AC", "FEAT-032/US-2/S10")]
    public async Task NoCandidates_NeverReadsTraits()
    {
        var own = Own();

        await _h.Matcher.RunAsync(own, Ct);

        _h.TraitSource.Requests.ShouldBeEmpty();
    }
}
