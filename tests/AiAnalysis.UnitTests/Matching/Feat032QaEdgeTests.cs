using AiAnalysis.Application.Matching;
using AiAnalysis.Domain;
using AIAnimalFind.Contracts.Ai;

namespace AiAnalysis.UnitTests.Matching;

/// <summary>FEAT-032 QA: boundaries of the conflict rule at the shipped defaults (0.7 / 0.5), multi-colour coats, cats and the full scoring chain.</summary>
public sealed class Feat032QaEdgeTests
{
    private static readonly MatchingOptions _o = new();

    private static ConflictTraits Pet(AnimalSize? size, double sizeConfidence, params ColourTrait[] colours) => new(size, size is null ? 0 : sizeConfidence, colours);

    private static ColourTrait C(string value, double confidence, bool alternative = false) => new(value, confidence, alternative);

    [Theory]
    [Trait("AC", "FEAT-032/US-2/S3")]
    [InlineData(0.70, true)]
    [InlineData(0.699, false)]
    [InlineData(0.69, false)]
    [InlineData(1.0, true)]
    [InlineData(0.0, false)]
    public void ShippedDefaults_ColourConfidenceLine_IsSeventyPercent(double confidence, bool conflict)
    {
        var own = Pet(null, 0, C("white", 0.97));
        var other = Pet(null, 0, C("reddish brown", confidence));

        TraitConflicts.Evaluate(own, other, _o).Colour.ShouldBe(conflict);
        TraitConflicts.Evaluate(other, own, _o).Colour.ShouldBe(conflict);
    }

    [Theory]
    [Trait("AC", "FEAT-032/US-2/S3")]
    [InlineData(0.70, true)]
    [InlineData(0.699, false)]
    public void ShippedDefaults_SizeConfidenceLine_IsSeventyPercent(double confidence, bool conflict)
    {
        var small = Pet(AnimalSize.Small, 0.95);
        var large = Pet(AnimalSize.Large, confidence);

        TraitConflicts.Evaluate(small, large, _o).Size.ShouldBe(conflict);
        TraitConflicts.Evaluate(large, small, _o).Size.ShouldBe(conflict);
    }

    [Theory]
    [Trait("AC", "FEAT-032/US-2/S4")]
    [InlineData(0.50, false)]
    [InlineData(0.49, true)]
    public void MultiColourCoat_SecondaryColourOfTheOtherSide_IsEvidenceOnlyFromHalfConfidence(double secondaryConfidence, bool conflict)
    {
        var lostBlack = Pet(null, 0, C("black", 0.9));
        var foundWhiteWithBlackPatches = Pet(null, 0, C("white", 0.9), C("black", secondaryConfidence));

        TraitConflicts.Evaluate(lostBlack, foundWhiteWithBlackPatches, _o).Colour.ShouldBe(conflict);
        TraitConflicts.Evaluate(foundWhiteWithBlackPatches, lostBlack, _o).Colour.ShouldBe(conflict);
    }

    [Theory]
    [Trait("AC", "FEAT-032/US-2/S4")]
    [InlineData("black and white", "white", false)]
    [InlineData("tan and white", "light brown", false)]
    [InlineData("black and white", "red", true)]
    [InlineData("white", "reddish brown", true)]
    [InlineData("white", "black", true)]
    [InlineData("tabby", "white", false)]
    [InlineData("rainbow", "white", false)]
    public void MultiColourAndPatternWords_ConflictOnlyWhenNoFamilyOverlaps(string lost, string found, bool conflict)
    {
        var a = Pet(null, 0, C(lost, 0.95));
        var b = Pet(null, 0, C(found, 0.95));

        TraitConflicts.Evaluate(a, b, _o).Colour.ShouldBe(conflict);
        TraitConflicts.Evaluate(b, a, _o).Colour.ShouldBe(conflict);
    }

    [Fact]
    [Trait("AC", "FEAT-032/US-2/S4")]
    public void AnAlternativeFlaggedColour_IsNeverTheConflictingPrimary()
    {
        var own = Pet(null, 0, C("white", 0.95, alternative: true));
        var other = Pet(null, 0, C("black", 0.95));

        TraitConflicts.Evaluate(own, other, _o).Colour.ShouldBeFalse();
        TraitConflicts.Evaluate(other, own, _o).Colour.ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-032/US-2/S8")]
    public void Cats_SmallAgainstLarge_AndWhiteAgainstBlack_ConflictLikeDogs()
    {
        var whiteSmall = Pet(AnimalSize.Small, 0.9, C("white", 0.9));
        var blackLarge = Pet(AnimalSize.Large, 0.9, C("black", 0.9));

        TraitConflicts.Evaluate(whiteSmall, blackLarge, _o).ShouldBe(new TraitConflict(true, true));
        TraitConflicts.Evaluate(blackLarge, whiteSmall, _o).ShouldBe(new TraitConflict(true, true));
    }

    [Fact]
    [Trait("AC", "FEAT-032/US-2/S9")]
    public void NoTraitsAtAll_NeverConflicts_AndFactorIsOne()
    {
        var conflict = TraitConflicts.Evaluate(ConflictTraits.None, Pet(AnimalSize.Large, 1, C("white", 1)), _o);

        conflict.Any.ShouldBeFalse();
        HybridScorer.ConflictFactor(conflict, _o).ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-032/US-1/S3")]
    public void ReportedPair_FullChainAtShippedDefaults_IsNotStored_AndNeverSimilar()
    {
        // Cosine 0.633 = the reported pair embedded with the label-free text v2 (calibration.md), 319 m, 1 day; the AI traits of the two listings.
        foreach (var cosine in new[] { 0.633, 0.60 })
        {
            var lost = Pet(AnimalSize.Small, 0.9, C("white", 0.97));
            var found = Pet(AnimalSize.Medium, 0.9, C("reddish brown", 0.85), C("white", 0.7), C("tan", 0.5));
            var conflict = TraitConflicts.Evaluate(lost, found, _o);
            var parts = HybridScorer.Score(1 - cosine, 319, 1, _o, conflict);

            conflict.Any.ShouldBeFalse();
            parts.Score.ShouldBe(0);
            HybridScorer.IsStored(parts.Score, _o).ShouldBeFalse();
            ReasonCodes.Of(parts, 319, 1).ShouldNotContain(MatchReasonCodes.SimilarAppearance);
        }
    }

    [Fact]
    [Trait("AC", "FEAT-032/US-1/S5")]
    public void CosineExactlyAtFloorAndCeiling_GiveZeroAndFullAppearance()
    {
        HybridScorer.Score(1 - 0.72, 0, 0, _o).Similarity.ShouldBe(0, 1e-9);
        HybridScorer.Score(1 - 0.90, 0, 0, _o).Similarity.ShouldBe(1, 1e-9);
    }
}
