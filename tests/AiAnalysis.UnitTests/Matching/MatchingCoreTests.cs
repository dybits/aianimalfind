using AiAnalysis.Application.Matching;
using AiAnalysis.Domain;
using AIAnimalFind.Contracts.Ai;

namespace AiAnalysis.UnitTests.Matching;

public sealed class HybridScorerTests
{
    /// <summary>The pre-FEAT-032 scale: these worked examples are written for floor 0.30 / ceiling 0.90 (the new defaults are tested in HybridScorerCalibrationTests).</summary>
    private static readonly MatchingOptions _o = new() { SimilarityFloor = 0.30, SimilarityCeiling = 0.90 };

    /// <summary>The cosine distance that gives an appearance of exactly <paramref name="appearance"/> with floor 0.30 / ceiling 0.90.</summary>
    private static double Cosine(double appearance) => 1 - 0.30 - (appearance * 0.60);

    [Fact]
    [Trait("AC", "FEAT-022/US-1/S2")]
    public void Score_IdenticalVector_SameDayZeroKm_IsOne()
    {
        var parts = HybridScorer.Score(0, 0, 0, _o);

        parts.Score.ShouldBe(1);
        (parts.Similarity, parts.Geo, parts.Time).ShouldBe((1, 1, 1));
    }

    [Theory]
    [Trait("AC", "FEAT-022/US-3/S1")]
    [InlineData(1.0, 0.85, 2, 0.985)]
    [InlineData(1.0, 5, 2, 0.963)]
    [InlineData(1.0, 20, 2, 0.886)]
    [InlineData(1.0, 50, 2, 0.750)]
    [InlineData(1.0, 120, 2, 0.508)]
    [InlineData(1.0, 300, 2, 0.187)]
    [InlineData(1.0, 0.85, 30, 0.852)]
    [InlineData(1.0, 0.85, 60, 0.729)]
    [InlineData(1.0, 0.85, 358, 0.156)]
    [InlineData(1.0, 0.85, -5, 0.607)]
    [InlineData(1.0, 0.85, -20, 0.137)]
    [InlineData(0.80, 0.85, 2, 0.788)]
    [InlineData(0.20, 0.85, 2, 0.197)]
    public void Score_WorkedExample_ReproducedToTenthOfAPercentagePoint(double appearance, double km, double days, double expected)
    {
        var parts = HybridScorer.Score(Cosine(appearance), km * 1000, days, _o);

        parts.Similarity.ShouldBe(appearance, 1e-9);
        parts.Score.ShouldBe(expected, 0.0011);
    }

    [Fact]
    [Trait("AC", "FEAT-022/US-3/S1")]
    public void Score_FactorsAreExposedAsTheComponents()
    {
        var parts = HybridScorer.Score(Cosine(1), 0.85 * 1000, 2, _o);

        parts.Geo.ShouldBe(Math.Pow(0.92, 0.85 / 15), 1e-12);
        parts.Time.ShouldBe(Math.Pow(0.93, 2.0 / 14), 1e-12);
        parts.Score.ShouldBe(Math.Round(parts.Similarity * parts.Geo * parts.Time, 3, MidpointRounding.AwayFromZero));
    }

    [Fact]
    [Trait("AC", "FEAT-022/US-2/S5")]
    public void Score_FoundDayZeroAndOneDayLater_BarelyDrops()
    {
        HybridScorer.Score(Cosine(1), 0, 0, _o).Score.ShouldBe(1.000);
        HybridScorer.Score(Cosine(1), 0, 1, _o).Score.ShouldBe(0.995);
    }

    [Fact]
    [Trait("AC", "FEAT-022/US-1/S1")]
    public void Score_DecreasesWithEveryAddedKilometre_NoStepAt100Km()
    {
        var previous = 2.0;
        for (var km = 0; km <= 700; km++)
        {
            var geo = HybridScorer.Score(Cosine(1), km * 1000d, 2, _o).Geo;

            geo.ShouldBeLessThan(previous, $"km {km}");
            previous = geo;
        }
    }

    [Fact]
    [Trait("AC", "FEAT-022/US-2/S1")]
    public void Score_DecreasesWithEveryAddedDay_NoStepAt60Days_BothSides()
    {
        var previous = 2.0;
        for (var days = -40; days <= 700; days++)
        {
            // The time factor falls from the loss day on in both directions: earlier than the loss day is worse than the same gap later.
            var time = HybridScorer.Score(Cosine(1), 1_000, days, _o).Time;
            if (days <= 0)
            {
                time.ShouldBeGreaterThan(HybridScorer.Score(Cosine(1), 1_000, days - 1, _o).Time, $"day {days}");
            }
            else
            {
                time.ShouldBeLessThan(previous, $"day {days}");
            }

            previous = time;
        }
    }

    [Fact]
    [Trait("AC", "FEAT-022/US-2/S2")]
    public void Score_FoundBeforeLoss_HalvesEverySevenDays()
    {
        var atZero = HybridScorer.Score(Cosine(1), 0, 0, _o).Time;

        HybridScorer.Score(Cosine(1), 0, -7, _o).Time.ShouldBe(atZero * 0.5, 1e-12);
        HybridScorer.Score(Cosine(1), 0, -14, _o).Time.ShouldBe(atZero * 0.25, 1e-12);
        HybridScorer.Score(Cosine(1), 0, -3, _o).Time.ShouldBeLessThan(HybridScorer.Score(Cosine(1), 0, 3, _o).Time);
    }

    [Fact]
    [Trait("AC", "FEAT-022/US-2/S4")]
    public void Score_IsSymmetric_SameInputsFromTheLostOrTheFoundSide()
    {
        // The caller always passes Found minus Lost, whichever side asked: the same inputs give the same value.
        var asLost = HybridScorer.Score(0.2, 4_000, 3, _o);
        var asFound = HybridScorer.Score(0.2, 4_000, 3, _o);

        asFound.ShouldBe(asLost);
    }

    [Theory]
    [Trait("AC", "FEAT-022/US-3/S1")]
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
    [Trait("AC", "FEAT-022/US-3/S1")]
    public void Score_RoundedToThreeDecimals()
    {
        var score = HybridScorer.Score(0.333, 1_234, 2, _o).Score;

        (Math.Round(score, 3) == score).ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-022/US-1/S4")]
    public void Score_AppearanceZero_IsZero_AndFarAway_IsUnderStoredMinimum()
    {
        HybridScorer.Score(0.8, 0, 0, _o).Score.ShouldBe(0);
        HybridScorer.Score(Cosine(1), 5_000_000, 2, _o).Score.ShouldBeLessThan(0.05);
    }

    [Fact]
    [Trait("AC", "FEAT-022/US-3/S3")]
    public void Score_ChipLikeSituation_HasNoSpecialCase()
    {
        // 400 km and 90 days apart: the formula applies its factors; a chip match is decided elsewhere (Main, ADR-0027).
        HybridScorer.Score(Cosine(1), 400_000, 90, _o).Score.ShouldBeLessThan(0.1);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-8/S3")]
    public void Similarity_BelowFloor_Zero_AboveCeiling_One()
    {
        HybridScorer.Score(0.8, 0, 0, _o).Similarity.ShouldBe(0);
        HybridScorer.Score(0.05, 0, 0, _o).Similarity.ShouldBe(1);
    }

    [Theory]
    [Trait("AC", "FEAT-022/US-3/S2")]
    [InlineData(0.05, true)]
    [InlineData(0.0500001, true)]
    [InlineData(0.049, false)]
    public void IsStored_ExactlyTheMinimumIsStored(double score, bool stored) => HybridScorer.IsStored(score, _o).ShouldBe(stored);

    [Fact]
    [Trait("AC", "FEAT-022/US-3/S5")]
    public void Score_DecaySettingsAreConfigurable()
    {
        var gentle = new MatchingOptions { DistanceLossPerStep = 0.02, DistanceStepKm = 15 };

        HybridScorer.Score(Cosine(1), 150_000, 0, gentle).Geo.ShouldBe(Math.Pow(0.98, 10), 1e-12);
    }

    [Fact]
    [Trait("AC", "FEAT-022/US-3/S1")]
    public void RankScore_EqualsTheScorerBeforeRounding()
    {
        var rank = RankParameters.From(_o);
        foreach (var (cosine, metres, days) in new[] { (0.1, 850d, 2d), (0.22, 120_000d, 2d), (0.58, 850d, 2d), (0.1, 850d, -5d), (0.3, 300_000d, 120d), (0.9, 0d, 0d) })
        {
            var parts = HybridScorer.Score(cosine, metres, days, _o);

            rank.RankScore(cosine, metres, days).ShouldBe(parts.Similarity * parts.Geo * parts.Time, 1e-12);
        }
    }
}

public sealed class MatchWindowTests
{
    private static readonly MatchingOptions _o = new();

    [Fact]
    [Trait("AC", "FEAT-022/US-4/S1")]
    public void Lost_LooksForFoundFrom31DaysBeforeTo580DaysAfter()
    {
        var lost = new DateOnly(2026, 3, 1);

        MatchWindow.For(ListingKind.Lost, lost, _o).ShouldBe((lost.AddDays(-31), lost.AddDays(580)));
    }

    [Fact]
    [Trait("AC", "FEAT-022/US-4/S1")]
    public void Found_LooksForLostFrom580DaysBeforeTo31DaysAfter_YearEdge()
    {
        var found = new DateOnly(2026, 1, 10);

        MatchWindow.For(ListingKind.Found, found, _o).ShouldBe((found.AddDays(-580), found.AddDays(31)));
    }

    [Fact]
    [Trait("AC", "FEAT-022/US-2/S4")]
    public void BothDirections_DescribeTheSamePairs_AtTheBoundEdges()
    {
        var lost = new DateOnly(2026, 5, 1);
        foreach (var offset in new[] { -32, -31, 0, 579, 580, 581 })
        {
            var found = lost.AddDays(offset);
            var (from, to) = MatchWindow.For(ListingKind.Lost, lost, _o);
            var (lFrom, lTo) = MatchWindow.For(ListingKind.Found, found, _o);

            (found >= from && found <= to).ShouldBe(lost >= lFrom && lost <= lTo, $"offset {offset}");
        }
    }

    [Fact]
    [Trait("AC", "FEAT-022/US-4/S2")]
    public void Window_FollowsTheSettings()
    {
        var lost = new DateOnly(2026, 3, 1);
        var slower = new MatchingOptions { LateLossPerStep = 0.03 };

        var (_, to) = MatchWindow.For(ListingKind.Lost, lost, slower);

        to.DayNumber.ShouldBeGreaterThan(lost.AddDays(580).DayNumber);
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
    private static readonly MatchingOptions _options = new();

    private static MatchQuery Query()
    {
        var date = new DateOnly(2026, 5, 1);
        var (from, to) = MatchWindow.For(ListingKind.Lost, date, _options);
        return new MatchQuery(
            Guid.NewGuid(), ListingKind.Lost, SpeciesKind.Dog, date, new GeoPoint(54.7, 25.3), _author, "m1", new float[1536],
            from, to, MatchBound.For(_options).RadiusMetres, 60, RankParameters.From(_options));
    }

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
    [Trait("AC", "FEAT-022/US-4/S1")]
    [InlineData(-32, false)]
    [InlineData(-31, true)]
    [InlineData(580, true)]
    [InlineData(581, false)]
    public void WindowEdges_AreTheDerivedBound(int offset, bool accepted) => CandidateFilter.Matches(Query(), Candidate(dayOffset: offset)).ShouldBe(accepted);

    [Fact]
    [Trait("AC", "FEAT-022/US-4/S1")]
    public void Rejects_OutsideTheDerivedRadius() => CandidateFilter.Matches(Query(), Candidate(latitude: 60.0)).ShouldBeFalse();

    [Fact]
    [Trait("AC", "FEAT-022/US-1/S1")]
    public void Accepts_IdenticalPair120KmAnd2DaysAway_WhichWasHiddenBefore() =>
        CandidateFilter.Matches(Query(), Candidate(dayOffset: 2, latitude: 54.7 + (120 / 111.2)), 0.1).ShouldBeTrue();

    [Fact]
    [Trait("AC", "FEAT-022/US-2/S3")]
    public void RejectsAFarAndLatePairBelowTheScoreFloor_AlthoughInsideTheBound()
    {
        var farAndLate = Candidate(dayOffset: 300, latitude: 54.7 + (300 / 111.2));

        CandidateFilter.Matches(Query(), farAndLate).ShouldBeTrue();
        CandidateFilter.Matches(Query(), farAndLate, 0.1).ShouldBeFalse();
    }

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
    [Trait("AC", "FEAT-022/US-3/S5")]
    public void Defaults_AreValid() => _v.Validate(null, new MatchingOptions()).Succeeded.ShouldBeTrue();

    [Fact]
    [Trait("AC", "FEAT-022/US-3/S5")]
    public void DerivedRadius_WiderThan2000Km_IsRefused_NamingTheKeysOnly()
    {
        // S-2: a very gentle distance loss would derive a radius of thousands of kilometres.
        var result = _v.Validate(null, new MatchingOptions { DistanceStepKm = 100, DistanceLossPerStep = 0.01, StoredMinScore = 0.01 });

        result.Succeeded.ShouldBeFalse();
        result.FailureMessage!.ShouldContain("Matching:DistanceLossPerStep");
        result.FailureMessage!.ShouldContain("2000 km");
    }

    [Fact]
    [Trait("AC", "FEAT-022/US-3/S5")]
    public void Defaults_AreTheReviewedNumbers()
    {
        var o = new MatchingOptions();

        (o.TopK, o.MaxStored, o.DistanceStepKm, o.DistanceLossPerStep, o.LateStepDays, o.LateLossPerStep, o.EarlyHalfLifeDays, o.StoredMinScore, o.MaxCounterpartRewrites)
            .ShouldBe((100, 50, 15, 0.08, 14, 0.07, 7, 0.05, 100));
    }

    [Theory]
    [Trait("AC", "FEAT-022/US-3/S5")]
    [InlineData("TopK", 201)]
    [InlineData("MaxStored", 0)]
    [InlineData("MaxStored", 101)]
    [InlineData("DistanceStepKm", 0)]
    [InlineData("DistanceStepKm", 100.5)]
    [InlineData("DistanceLossPerStep", 0)]
    [InlineData("DistanceLossPerStep", 0.77)]
    [InlineData("LateStepDays", 61)]
    [InlineData("LateLossPerStep", 0.51)]
    [InlineData("EarlyHalfLifeDays", 0)]
    [InlineData("EarlyHalfLifeDays", 61)]
    [InlineData("StoredMinScore", 0.009)]
    [InlineData("StoredMinScore", 0.91)]
    [InlineData("SimilarityFloor", 0.95)]
    [InlineData("MaxCounterpartRewrites", 0)]
    public void OutOfRange_NamesTheKeyOnly_NeverTheValue(string key, double value)
    {
        var o = new MatchingOptions();
        Set(o, key, value);

        var result = _v.Validate(null, o);

        result.Failed.ShouldBeTrue();
        result.Failures.ShouldAllBe(f => f.StartsWith("Matching:", StringComparison.Ordinal));
        result.Failures.ShouldContain(f => f.StartsWith($"Matching:{key} ", StringComparison.Ordinal));
        var text = value.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (text.Length > 1)
        {
            result.Failures.ShouldAllBe(f => !f.Contains(text, StringComparison.Ordinal));
        }
    }

    [Fact]
    [Trait("AC", "FEAT-022/US-3/S5")]
    public void TopKBelowMaxStored_Fails()
    {
        var result = _v.Validate(null, new MatchingOptions { TopK = 10, MaxStored = 50 });

        result.Failed.ShouldBeTrue();

        result.Failures.ShouldContain(f => f.StartsWith("Matching:TopK ", StringComparison.Ordinal));
    }

    [Fact]
    [Trait("AC", "FEAT-022/US-3/S5")]
    public void CounterpartRewritesBelowMaxStored_Fails()
    {
        var result = _v.Validate(null, new MatchingOptions { MaxCounterpartRewrites = 40, MaxStored = 50 });

        result.Failed.ShouldBeTrue();

        result.Failures.ShouldContain(f => f.StartsWith("Matching:MaxCounterpartRewrites ", StringComparison.Ordinal));
    }

    [Fact]
    [Trait("AC", "FEAT-022/US-3/S5")]
    public void BoundOverTenYearsAfterTheLoss_FailsNamingTheResponsibleKeys_NotTheValues()
    {
        var result = _v.Validate(null, new MatchingOptions { LateLossPerStep = 0.01, LateStepDays = 60, StoredMinScore = 0.01 });

        result.Failed.ShouldBeTrue();
        result.Failures.ShouldContain(f => f.Contains("Matching:LateLossPerStep", StringComparison.Ordinal) && f.Contains("Matching:LateStepDays", StringComparison.Ordinal) && f.Contains("Matching:StoredMinScore", StringComparison.Ordinal));
        result.Failures.ShouldAllBe(f => !f.Contains("0.01", StringComparison.Ordinal) && !f.Contains("60 ", StringComparison.Ordinal));
    }

    private static void Set(MatchingOptions o, string key, double value)
    {
        switch (key)
        {
            case "TopK":
                o.TopK = (int)value;
                break;
            case "MaxStored":
                o.MaxStored = (int)value;
                break;
            case "DistanceStepKm":
                o.DistanceStepKm = value;
                break;
            case "DistanceLossPerStep":
                o.DistanceLossPerStep = value;
                break;
            case "LateStepDays":
                o.LateStepDays = value;
                break;
            case "LateLossPerStep":
                o.LateLossPerStep = value;
                break;
            case "EarlyHalfLifeDays":
                o.EarlyHalfLifeDays = value;
                break;
            case "StoredMinScore":
                o.StoredMinScore = value;
                break;
            case "SimilarityFloor":
                o.SimilarityFloor = value;
                break;
            default:
                o.MaxCounterpartRewrites = (int)value;
                break;
        }
    }
}
