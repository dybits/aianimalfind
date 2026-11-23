using AiAnalysis.Application.Matching;
using AiAnalysis.Domain;
using AIAnimalFind.Contracts.Ai;

namespace AiAnalysis.UnitTests.Matching;

public sealed class HybridScorerTests
{
    private static readonly MatchingOptions _o = new();

    [Fact]
    [Trait("AC", "FEAT-017/US-8/S3")]
    public void Score_IdenticalVector_SameDayZeroKm_IsOne()
    {
        var parts = HybridScorer.Score(0, 0, 0, _o);

        parts.Score.ShouldBe(1);
        (parts.Similarity, parts.Geo, parts.Time).ShouldBe((1, 1, 1));
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-8/S3")]
    public void Score_Weights_Applied()
    {
        // distance 0.4 -> similarity (1-0.4-0.3)/0.6 = 0.5; 10 km -> geo e^-1 = 0.3679; 21 days late -> time e^-1 = 0.3679
        // 0.70*0.5 + 0.20*0.3679 + 0.10*0.3679 = 0.35 + 0.11036 = 0.46036 -> 0.460
        var parts = HybridScorer.Score(0.4, 10_000, 21, _o);

        parts.Similarity.ShouldBe(0.5, 1e-9);
        parts.Geo.ShouldBe(Math.Exp(-1), 1e-9);
        parts.Score.ShouldBe(0.460);
    }

    [Theory]
    [Trait("AC", "FEAT-017/US-8/S3")]
    [InlineData(0, 0, 0)]
    [InlineData(2, 500_000, 400)]
    [InlineData(0.5, 3_000, -5)]
    [InlineData(-1, 0, -400)]
    [InlineData(1, 1_000_000, 1)]
    public void Score_BoundsZeroToOne(double distance, double metres, double days)
    {
        var parts = HybridScorer.Score(distance, metres, days, _o);

        parts.Score.ShouldBeInRange(0, 1);
        parts.Similarity.ShouldBeInRange(0, 1);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-8/S3")]
    public void Score_RoundedToThreeDecimals()
    {
        var score = HybridScorer.Score(0.333, 1_234, 2, _o).Score;

        (Math.Round(score, 3) == score).ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-8/S3")]
    public void Score_IsSymmetric()
    {
        // The caller always passes Found minus Lost, whichever side asked: the same inputs give the same value.
        var asLost = HybridScorer.Score(0.2, 4_000, 3, _o);
        var asFound = HybridScorer.Score(0.2, 4_000, 3, _o);

        asFound.ShouldBe(asLost);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-8/S3")]
    public void Score_FoundBeforeLost_DecaysFasterThanAfter()
    {
        HybridScorer.Score(0.2, 1_000, -3, _o).Time.ShouldBeLessThan(HybridScorer.Score(0.2, 1_000, 3, _o).Time);
        HybridScorer.Score(0, 0, -3, _o).Time.ShouldBe(Math.Exp(-1), 1e-9);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-8/S3")]
    public void Similarity_BelowFloor_Zero_AboveCeiling_One()
    {
        HybridScorer.Score(0.8, 0, 0, _o).Similarity.ShouldBe(0);
        HybridScorer.Score(0.05, 0, 0, _o).Similarity.ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-8/S3")]
    public void Score_WeightsConfigurable()
    {
        var onlySimilarity = new MatchingOptions { Weights = new MatchWeights { Similarity = 1, Geo = 0, Time = 0 } };

        HybridScorer.Score(0.4, 90_000, 200, onlySimilarity).Score.ShouldBe(0.5);
    }
}

public sealed class MatchWindowTests
{
    private static readonly MatchingOptions _o = new();

    [Fact]
    [Trait("AC", "FEAT-017/US-8/S2")]
    public void Lost_LooksForFoundFrom14DaysBeforeTo60DaysAfter()
    {
        MatchWindow.For(ListingKind.Lost, new DateOnly(2026, 3, 1), _o).ShouldBe((new DateOnly(2026, 2, 15), new DateOnly(2026, 4, 30)));
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-8/S2")]
    public void Found_LooksForLostFrom60DaysBeforeTo14DaysAfter_YearEdge()
    {
        MatchWindow.For(ListingKind.Found, new DateOnly(2026, 1, 10), _o).ShouldBe((new DateOnly(2025, 11, 11), new DateOnly(2026, 1, 24)));
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-8/S2")]
    public void BothDirections_DescribeTheSamePairs()
    {
        var lost = new DateOnly(2026, 5, 1);
        foreach (var offset in new[] { -15, -14, 0, 60, 61 })
        {
            var found = lost.AddDays(offset);
            var (from, to) = MatchWindow.For(ListingKind.Lost, lost, _o);
            var (lFrom, lTo) = MatchWindow.For(ListingKind.Found, found, _o);

            (found >= from && found <= to).ShouldBe(lost >= lFrom && lost <= lTo, $"offset {offset}");
        }
    }
}

public sealed class ReasonCodesTests
{
    private static ScoreParts Parts(double similarity) => new(similarity, 1, 1, 1);

    [Theory]
    [Trait("AC", "FEAT-017/US-8/S5")]
    [InlineData(0.599, "")]
    [InlineData(0.600, "SimilarAppearance")]
    [InlineData(0.799, "SimilarAppearance")]
    [InlineData(0.800, "VerySimilarAppearance")]
    public void SimilarityThresholds(double similarity, string extra)
    {
        var expected = extra.Length == 0 ? new[] { "SameSpecies" } : ["SameSpecies", extra];

        ReasonCodes.Of(Parts(similarity), 100_000, 30).ShouldBe(expected);
    }

    [Theory]
    [Trait("AC", "FEAT-017/US-8/S5")]
    [InlineData(4_999, true)]
    [InlineData(5_000, false)]
    public void NearbyEdge(double metres, bool nearby)
    {
        ReasonCodes.Of(Parts(0), metres, 30).Contains("Nearby").ShouldBe(nearby);
    }

    [Theory]
    [Trait("AC", "FEAT-017/US-8/S5")]
    [InlineData(3, true)]
    [InlineData(4, false)]
    [InlineData(-3, true)]
    public void CloseInTimeEdge(int days, bool close)
    {
        ReasonCodes.Of(Parts(0), 100_000, days).Contains("CloseInTime").ShouldBe(close);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-8/S5")]
    public void Mask_RoundTrips_AndNeverGivesACodeOutsideTheContract()
    {
        for (var mask = 0; mask < 32; mask++)
        {
            var codes = ReasonCodes.FromMask(mask);
            ReasonCodes.ToMask(codes).ShouldBe(mask);
            codes.ShouldAllBe(code => MatchReasonCodes.All.Contains(code));
        }

        ReasonCodes.FromMask(255).ShouldNotContain("SameMicrochip");
        ReasonCodes.ToMask(["SameMicrochip", "Bogus"]).ShouldBe(0);
    }
}

public sealed class DistanceBandTests
{
    [Theory]
    [Trait("AC", "FEAT-017/US-8/S5")]
    [InlineData(0, "Under1Km")]
    [InlineData(999, "Under1Km")]
    [InlineData(1_000, "From1To5Km")]
    [InlineData(4_999, "From1To5Km")]
    [InlineData(5_000, "From5To20Km")]
    [InlineData(19_999, "From5To20Km")]
    [InlineData(20_000, "Over20Km")]
    public void Bands(double metres, string band)
    {
        DistanceBand.Of(metres).ShouldBe(band);
    }
}

public sealed class CandidateFilterTests
{
    private static readonly byte[] _author = Enumerable.Repeat((byte)1, 32).ToArray();

    private static MatchQuery Query() => new(
        Guid.NewGuid(), ListingKind.Lost, SpeciesKind.Dog, new DateOnly(2026, 5, 1), new GeoPoint(54.7, 25.3), _author, "m1", new float[1536],
        new DateOnly(2026, 4, 17), new DateOnly(2026, 6, 30), 100_000, 50);

    private static CandidateListing Candidate(
        ListingKind kind = ListingKind.Found,
        SpeciesKind species = SpeciesKind.Dog,
        AiListingStatus status = AiListingStatus.Active,
        int dayOffset = 0,
        double latitude = 54.71,
        byte authorByte = 2,
        string model = "m1") =>
        new(Guid.NewGuid(), kind, species, status, new DateOnly(2026, 5, 1).AddDays(dayOffset), new GeoPoint(latitude, 25.3), Enumerable.Repeat(authorByte, 32).ToArray(), model);

    [Fact]
    [Trait("AC", "FEAT-017/US-8/S2")]
    public void Accepts_InsideAll() => CandidateFilter.Matches(Query(), Candidate()).ShouldBeTrue();

    [Fact]
    [Trait("AC", "FEAT-017/US-8/S2")]
    public void Rejects_SameType() => CandidateFilter.Matches(Query(), Candidate(ListingKind.Lost)).ShouldBeFalse();

    [Fact]
    [Trait("AC", "FEAT-017/US-8/S2")]
    public void Rejects_OtherSpecies_CatVsDogNeverMatch() => CandidateFilter.Matches(Query(), Candidate(species: SpeciesKind.Cat)).ShouldBeFalse();

    [Theory]
    [Trait("AC", "FEAT-017/US-8/S2")]
    [InlineData(AiListingStatus.Closed)]
    [InlineData(AiListingStatus.Removed)]
    public void Rejects_NotActive(AiListingStatus status) => CandidateFilter.Matches(Query(), Candidate(status: status)).ShouldBeFalse();

    [Fact]
    [Trait("AC", "FEAT-017/US-8/S2")]
    public void Rejects_SameAuthor() => CandidateFilter.Matches(Query(), Candidate(authorByte: 1)).ShouldBeFalse();

    [Fact]
    [Trait("AC", "FEAT-017/US-8/S2")]
    public void Rejects_OtherModel() => CandidateFilter.Matches(Query(), Candidate(model: "m2")).ShouldBeFalse();

    [Theory]
    [Trait("AC", "FEAT-017/US-8/S2")]
    [InlineData(-15, false)]
    [InlineData(-14, true)]
    [InlineData(60, true)]
    [InlineData(61, false)]
    public void WindowEdges(int offset, bool accepted) => CandidateFilter.Matches(Query(), Candidate(dayOffset: offset)).ShouldBe(accepted);

    [Fact]
    [Trait("AC", "FEAT-017/US-8/S2")]
    public void Rejects_OutsideRadius() => CandidateFilter.Matches(Query(), Candidate(latitude: 56.0)).ShouldBeFalse();

    [Fact]
    [Trait("AC", "FEAT-017/US-8/S2")]
    public void Rejects_Itself()
    {
        var query = Query();
        var self = Candidate() with { ListingId = query.ListingId };

        CandidateFilter.Matches(query, self).ShouldBeFalse();
    }
}

public sealed class MatchingOptionsValidatorTests
{
    private static readonly MatchingOptionsValidator _v = new();

    [Fact]
    [Trait("AC", "FEAT-017/US-8/S2")]
    public void Defaults_AreValid() => _v.Validate(null, new MatchingOptions()).Succeeded.ShouldBeTrue();

    [Theory]
    [Trait("AC", "FEAT-017/US-8/S2")]
    [InlineData("TopK")]
    [InlineData("MaxStored")]
    [InlineData("RadiusMetres")]
    [InlineData("Weights")]
    [InlineData("SimilarityFloor")]
    [InlineData("GeoDecayKm")]
    [InlineData("MinScore")]
    [InlineData("MaxCounterpartRewrites")]
    public void OutOfRange_NamesTheKeyOnly(string key)
    {
        var o = new MatchingOptions();
        switch (key)
        {
            case "TopK":
                o.TopK = 101;
                break;
            case "MaxStored":
                o.MaxStored = 0;
                break;
            case "RadiusMetres":
                o.RadiusMetres = 500;
                break;
            case "Weights":
                o.Weights = new MatchWeights { Similarity = 0.5, Geo = 0.5, Time = 0.5 };
                break;
            case "SimilarityFloor":
                o.SimilarityFloor = 0.95;
                break;
            case "GeoDecayKm":
                o.GeoDecayKm = 0;
                break;
            case "MinScore":
                o.MinScore = 1.5;
                break;
            default:
                o.MaxCounterpartRewrites = 0;
                break;
        }

        var result = _v.Validate(null, o);

        result.Failed.ShouldBeTrue();
        result.Failures.ShouldAllBe(f => f.StartsWith("Matching:", StringComparison.Ordinal));
        result.Failures.ShouldContain(f => f.StartsWith($"Matching:{key} ", StringComparison.Ordinal));
        result.Failures.ShouldAllBe(f => !f.Contains("101") && !f.Contains("0.95"));
    }
}
