using AiAnalysis.Application.Matching;
using AIAnimalFind.Contracts.Ai;

namespace AiAnalysis.UnitTests.Matching;

/// <summary>FEAT-032 T4: the calibrated scale, the conflict factor and the reasons (pure scorer, shipped defaults).</summary>
public sealed class HybridScorerCalibrationTests
{
    private static readonly MatchingOptions _o = new();
    private static readonly MatchingOptions _legacy = new() { SimilarityFloor = 0.30, SimilarityCeiling = 0.90 };

    [Theory]
    [Trait("AC", "FEAT-032/US-1/S4")]
    [InlineData(0.97, 500, 1)]
    [InlineData(1.0, 0, 0)]
    public void NearIdenticalPair_StaysAtLeastNinetyPercent(double cosine, double metres, double days)
    {
        HybridScorer.Score(1 - cosine, metres, days, _o).Score.ShouldBeGreaterThanOrEqualTo(0.90);
    }

    [Fact]
    [Trait("AC", "FEAT-032/US-1/S5")]
    public void AppearanceIsClamped_AtFloorAndCeiling_NeverNegativeOrAboveOne()
    {
        HybridScorer.Score(1 - _o.SimilarityFloor, 0, 0, _o).Similarity.ShouldBe(0);
        HybridScorer.Score(1 - (_o.SimilarityFloor - 0.2), 0, 0, _o).Similarity.ShouldBe(0);
        HybridScorer.Score(1 - _o.SimilarityCeiling, 0, 0, _o).Similarity.ShouldBe(1, 1e-9);
        HybridScorer.Score(0, 0, 0, _o).Similarity.ShouldBe(1);
        HybridScorer.Score(2, 0, 0, _o).Similarity.ShouldBe(0);
    }

    [Fact]
    [Trait("AC", "FEAT-032/US-1/S1")]
    public void NewScale_NeverScoresAnyPairHigherThanTheOldScale_ForCosine0To1()
    {
        for (var thousandths = 0; thousandths <= 1000; thousandths++)
        {
            var distance = 1 - (thousandths / 1000.0);
            var added = HybridScorer.Score(distance, 300, 1, _o);
            var old = HybridScorer.Score(distance, 300, 1, _legacy);

            added.Similarity.ShouldBeLessThanOrEqualTo(old.Similarity + 1e-12, $"cosine {thousandths / 1000.0}");
            added.Score.ShouldBeLessThanOrEqualTo(old.Score + 1e-12, $"cosine {thousandths / 1000.0}");
        }
    }

    [Fact]
    [Trait("AC", "FEAT-032/US-1/S3")]
    public void ReportedPairCosine_OnTheNewScale_FallsFarBelowThirtyPercent()
    {
        var parts = HybridScorer.Score(1 - 0.771, 319, 1, _o);

        parts.Score.ShouldBeLessThan(0.30);
        ReasonCodes.Of(parts, 319, 1).ShouldNotContain(MatchReasonCodes.SimilarAppearance);
    }

    [Theory]
    [Trait("AC", "FEAT-032/US-2/S1")]
    [InlineData(true, false, 0.5)]
    [InlineData(false, true, 0.7)]
    [InlineData(true, true, 0.35)]
    [InlineData(false, false, 1.0)]
    public void ConflictFactor_MultipliesTheScore_AndSimilarityStaysUnpenalised(bool colour, bool size, double factor)
    {
        var plain = HybridScorer.Score(0.04, 0, 0, _o);
        var penalised = HybridScorer.Score(0.04, 0, 0, _o, new TraitConflict(colour, size));

        HybridScorer.ConflictFactor(new TraitConflict(colour, size), _o).ShouldBe(factor, 1e-12);
        penalised.Similarity.ShouldBe(plain.Similarity);
        penalised.Score.ShouldBe(Math.Round(plain.Similarity * plain.Geo * plain.Time * factor, 3, MidpointRounding.AwayFromZero));
        penalised.Score.ShouldBeLessThanOrEqualTo(plain.Score);
        penalised.Score.ShouldBeGreaterThanOrEqualTo(0);
    }

    [Fact]
    [Trait("AC", "FEAT-032/US-2/S9")]
    public void PenalisedNeverAboveUnpenalised_OverTheGrid()
    {
        foreach (var cosine in new[] { 0.5, 0.75, 0.8, 0.9, 0.95, 1.0 })
        {
            foreach (var conflict in new[] { new TraitConflict(true, false), new TraitConflict(false, true), new TraitConflict(true, true) })
            {
                var plain = HybridScorer.Score(1 - cosine, 2000, 5, _o).Score;
                var penalised = HybridScorer.Score(1 - cosine, 2000, 5, _o, conflict).Score;

                penalised.ShouldBeLessThanOrEqualTo(plain);
                penalised.ShouldBeGreaterThanOrEqualTo(0);
            }
        }
    }

    [Fact]
    [Trait("AC", "FEAT-032/US-2/S1")]
    public void Reasons_AConflictRemovesSimilarCodes_AndAddsTheDifferentCodes()
    {
        var parts = HybridScorer.Score(0.02, 100, 0, _o, new TraitConflict(true, true));

        parts.Similarity.ShouldBeGreaterThanOrEqualTo(ReasonCodes.VerySimilarThreshold);
        var codes = ReasonCodes.Of(parts, 100, 0);

        codes.ShouldBe([MatchReasonCodes.SameSpecies, MatchReasonCodes.Nearby, MatchReasonCodes.CloseInTime, MatchReasonCodes.DifferentColour, MatchReasonCodes.DifferentSize]);
        ReasonCodes.FromMask(ReasonCodes.ToMask(codes)).ShouldBe(codes);
    }

    [Fact]
    [Trait("AC", "FEAT-032/US-2/S2")]
    public void Reasons_OneConflict_OnlyItsOwnCode_AndNoConflictKeepsTheSimilarCode()
    {
        var size = ReasonCodes.Of(HybridScorer.Score(0.02, 100, 0, _o, new TraitConflict(false, true)), 100, 0);
        var plain = ReasonCodes.Of(HybridScorer.Score(0.02, 100, 0, _o), 100, 0);

        size.ShouldContain(MatchReasonCodes.DifferentSize);
        size.ShouldNotContain(MatchReasonCodes.DifferentColour);
        size.ShouldNotContain(MatchReasonCodes.VerySimilarAppearance);
        plain.ShouldContain(MatchReasonCodes.VerySimilarAppearance);
        plain.ShouldNotContain(MatchReasonCodes.DifferentSize);
    }

    [Fact]
    [Trait("AC", "FEAT-032/US-2")]
    public void Mask_BitsAre32And64_AndEveryCodeRoundTrips()
    {
        ReasonCodes.ToMask([MatchReasonCodes.DifferentColour]).ShouldBe(32);
        ReasonCodes.ToMask([MatchReasonCodes.DifferentSize]).ShouldBe(64);
        for (var mask = 0; mask < 128; mask++)
        {
            var codes = ReasonCodes.FromMask(mask);
            ReasonCodes.ToMask(codes).ShouldBe(mask);
            codes.ShouldAllBe(code => MatchReasonCodes.All.Contains(code));
        }
    }
}
