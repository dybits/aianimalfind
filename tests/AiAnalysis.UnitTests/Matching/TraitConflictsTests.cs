using AiAnalysis.Application.Matching;
using AiAnalysis.Domain;

namespace AiAnalysis.UnitTests.Matching;

public sealed class ColourFamiliesTests
{
    [Theory]
    [InlineData("white", ColourFamily.White)]
    [InlineData("Off-White", ColourFamily.White)]
    [InlineData("reddish brown", ColourFamily.Red | ColourFamily.Brown)]
    [InlineData("black and tan", ColourFamily.Black | ColourFamily.Tan)]
    [InlineData("light brown", ColourFamily.Tan)]
    [InlineData("dark brown", ColourFamily.Brown)]
    [InlineData("light golden", ColourFamily.Cream)]
    [InlineData("salt and pepper", ColourFamily.Grey)]
    [InlineData("tabby grey", ColourFamily.Grey)]
    [InlineData("deep chocolate", ColourFamily.Brown)]
    [InlineData("tabby", ColourFamily.None)]
    [InlineData("strawberry blonde", ColourFamily.Cream)]
    [InlineData("rainbow", ColourFamily.None)]
    [InlineData("", ColourFamily.None)]
    [InlineData(null, ColourFamily.None)]
    [Trait("AC", "FEAT-032/US-2")]
    public void Of_MapsWordsAndPhrases(string? colour, ColourFamily expected)
    {
        ColourFamilies.Of(colour).ShouldBe(expected);
    }

    [Fact]
    [Trait("AC", "FEAT-032/US-2")]
    public void AreCompatible_IsSymmetric_AndReflexiveOverEveryFamily()
    {
        var all = Enum.GetValues<ColourFamily>().Where(f => f != ColourFamily.None).ToList();
        foreach (var a in all)
        {
            ColourFamilies.AreCompatible(a, a).ShouldBeTrue();
            foreach (var b in all)
            {
                ColourFamilies.AreCompatible(a, b).ShouldBe(ColourFamilies.AreCompatible(b, a), $"{a}/{b}");
            }
        }

        ColourFamilies.AreCompatible(ColourFamily.White, ColourFamily.Black).ShouldBeFalse();
        ColourFamilies.AreCompatible(ColourFamily.White, ColourFamily.Red | ColourFamily.Brown).ShouldBeFalse();
        ColourFamilies.AreCompatible(ColourFamily.Tan, ColourFamily.Tan).ShouldBeTrue();
        ColourFamilies.AreCompatible(ColourFamily.None, ColourFamily.White).ShouldBeFalse();
    }
}

public sealed class TraitConflictsTests
{
    private const double Min = 0.8;
    private const double Evidence = 0.5;

    private static ConflictTraits Dog(AnimalSize? size = null, double sizeConfidence = 0.9, params ColourTrait[] colours) => new(size, size is null ? 0 : sizeConfidence, colours);

    private static ColourTrait C(string value, double confidence, bool alternative = false) => new(value, confidence, alternative);

    private static TraitConflict Eval(ConflictTraits a, ConflictTraits b) => TraitConflicts.Evaluate(a, b, Min, Evidence);

    [Fact]
    [Trait("AC", "FEAT-032/US-2/S1")]
    public void WhiteAgainstReddishBrown_BothConfident_IsAColourConflict()
    {
        Eval(Dog(colours: C("white", 0.97)), Dog(colours: C("reddish brown", 0.85))).Colour.ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-032/US-2/S2")]
    public void SmallAgainstLarge_BothConfident_IsASizeConflict()
    {
        Eval(Dog(AnimalSize.Small), Dog(AnimalSize.Large)).Size.ShouldBeTrue();
    }

    [Theory]
    [InlineData(AnimalSize.Small, AnimalSize.Medium)]
    [InlineData(AnimalSize.Medium, AnimalSize.Large)]
    [InlineData(AnimalSize.Small, AnimalSize.Small)]
    [InlineData(AnimalSize.Large, AnimalSize.Large)]
    [Trait("AC", "FEAT-032/US-2/S2")]
    public void AdjacentOrEqualSizes_NeverConflict(AnimalSize a, AnimalSize b)
    {
        Eval(Dog(a), Dog(b)).Size.ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-032/US-2/S3")]
    public void LowConfidenceColour_GivesNoConflict()
    {
        var conflict = Eval(Dog(colours: C("white", 0.97)), Dog(colours: C("reddish brown", 0.4)));

        conflict.Colour.ShouldBeFalse();
        conflict.Any.ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-032/US-2/S3")]
    public void LowConfidenceSize_GivesNoConflict()
    {
        Eval(Dog(AnimalSize.Small, 0.79), Dog(AnimalSize.Large, 0.95)).Size.ShouldBeFalse();
        Eval(Dog(AnimalSize.Small, 0.8), Dog(AnimalSize.Large, 0.8)).Size.ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-032/US-2/S4")]
    public void BlackAndWhiteAgainstWhite_IsNoConflict()
    {
        Eval(Dog(colours: [C("white", 0.9), C("black", 0.8)]), Dog(colours: C("white", 0.9))).Colour.ShouldBeFalse();
        Eval(Dog(colours: C("black", 0.9)), Dog(colours: [C("white", 0.9), C("black", 0.7)])).Colour.ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-032/US-1/S3")]
    public void ReportedPair_WhiteAgainstReddishBrownWithWhiteAndTan_IsNoColourConflict()
    {
        var own = Dog(AnimalSize.Small, 0.9, C("white", 0.97));
        var other = Dog(AnimalSize.Medium, 0.9, C("reddish brown", 0.85), C("white", 0.7), C("tan", 0.5));

        Eval(own, other).Any.ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-032/US-2/S5")]
    public void TanAgainstLightBrown_IsNoConflict()
    {
        Eval(Dog(colours: C("tan", 0.9)), Dog(colours: C("light brown", 0.9))).Colour.ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-032/US-2/S6")]
    public void MissingOrUnknownTraits_NeverConflict()
    {
        Eval(ConflictTraits.None, Dog(AnimalSize.Large, 0.9, C("black", 0.9))).Any.ShouldBeFalse();
        Eval(Dog(AnimalSize.Small, 0.9, C("white", 0.9)), ConflictTraits.None).Any.ShouldBeFalse();
        Eval(Dog(colours: C("tabby", 0.95)), Dog(colours: C("black", 0.95))).Colour.ShouldBeFalse();
        Eval(Dog(colours: C("rainbow", 0.95)), Dog(colours: C("black", 0.95))).Colour.ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-032/US-2/S7")]
    public void WeakTraits_AreNotPartOfTheInput()
    {
        typeof(ConflictTraits).GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance).Select(p => p.Name).ShouldBe(["Size", "SizeConfidence", "Colours"]);
    }

    [Fact]
    [Trait("AC", "FEAT-032/US-2/S8")]
    public void WhiteCatAgainstBlackCat_IsAColourConflict()
    {
        Eval(Dog(colours: C("white", 0.95)), Dog(colours: C("black", 0.95))).Colour.ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-032/US-2/S9")]
    public void BothConflicts_AreReportedTogether()
    {
        var conflict = Eval(Dog(AnimalSize.Small, 0.9, C("white", 0.95)), Dog(AnimalSize.Large, 0.9, C("black", 0.95)));

        conflict.Colour.ShouldBeTrue();
        conflict.Size.ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-032/US-2")]
    public void AlternativeColour_IsNeverThePrimary_ButStillShowsCompatibility()
    {
        // Own primary is white; a weak alternative (black, 0.4) is neither the primary nor evidence of compatibility.
        Eval(Dog(colours: [C("white", 0.9), C("black", 0.4, alternative: true)]), Dog(colours: C("black", 0.9))).Colour.ShouldBeTrue();

        // A confident alternative is evidence from the other side's primary (black), so the pair is not a conflict.
        Eval(Dog(colours: [C("white", 0.9), C("black", 0.9, alternative: true)]), Dog(colours: C("black", 0.9))).Colour.ShouldBeFalse();

        // The other side's alternative with enough confidence supports compatibility.
        Eval(Dog(colours: C("white", 0.9)), Dog(colours: [C("black", 0.9), C("white", 0.6, alternative: true)])).Colour.ShouldBeFalse();
        Eval(Dog(colours: C("white", 0.9)), Dog(colours: [C("black", 0.9), C("white", 0.4, alternative: true)])).Colour.ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-032/US-2")]
    public void Evaluate_IsSymmetric_OverAGeneratedGrid()
    {
        string[] words = ["white", "black", "reddish brown", "tan", "light brown", "grey", "golden", "tabby", "cream", "black and tan", "blue", "unknownword"];
        double[] confidences = [0.3, 0.5, 0.79, 0.8, 0.97];
        AnimalSize?[] sizes = [null, AnimalSize.Small, AnimalSize.Medium, AnimalSize.Large];

        var traits = new List<ConflictTraits>();
        foreach (var first in words)
        {
            foreach (var second in words)
            {
                foreach (var confidence in confidences)
                {
                    foreach (var size in sizes)
                    {
                        traits.Add(new ConflictTraits(size, confidence, [C(first, confidence), C(second, 0.6, alternative: confidence < 0.8)]));
                    }
                }
            }
        }

        // Pair every trait set with a rotated neighbour so the grid stays small but varied.
        for (var i = 0; i < traits.Count; i++)
        {
            var a = traits[i];
            var b = traits[(i * 7 + 13) % traits.Count];
            Eval(a, b).ShouldBe(Eval(b, a), $"pair {i}");
        }
    }
}
