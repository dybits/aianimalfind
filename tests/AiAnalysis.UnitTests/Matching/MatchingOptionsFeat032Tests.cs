using AiAnalysis.Application.Matching;

namespace AiAnalysis.UnitTests.Matching;

/// <summary>FEAT-032 T3: the new scoring settings and their bounds (the messages name the key only).</summary>
public sealed class MatchingOptionsFeat032Tests
{
    private static readonly MatchingOptionsValidator _v = new();

    [Fact]
    [Trait("AC", "FEAT-032/US-1/S6")]
    public void Defaults_AreValid_AndHoldTheNewKeys()
    {
        var o = new MatchingOptions();

        _v.Validate(null, o).Succeeded.ShouldBeTrue();
        (o.TopK, o.MinConflictConfidence, o.ColourConflictFactor, o.SizeConflictFactor, o.ColourEvidenceMinConfidence, o.RescoreBudget)
            .ShouldBe((100, 0.8, 0.5, 0.7, 0.5, TimeSpan.FromMinutes(5)));
    }

    [Theory]
    [Trait("AC", "FEAT-032/US-1/S6")]
    [InlineData("SimilarityFloor", 0.29)]
    [InlineData("SimilarityFloor", 1.0)]
    [InlineData("SimilarityCeiling", 0.89)]
    [InlineData("SimilarityCeiling", 0.98)]
    [InlineData("MinConflictConfidence", 0.49)]
    [InlineData("MinConflictConfidence", 1.01)]
    [InlineData("ColourConflictFactor", 0)]
    [InlineData("ColourConflictFactor", 1.2)]
    [InlineData("SizeConflictFactor", 0)]
    [InlineData("SizeConflictFactor", 1.2)]
    [InlineData("ColourEvidenceMinConfidence", -0.1)]
    [InlineData("ColourEvidenceMinConfidence", 0.9)]
    [InlineData("RescoreBudgetSeconds", 29)]
    [InlineData("RescoreBudgetSeconds", 481)]
    public void OutOfRange_NamesTheKeyOnly_NeverTheValue(string key, double value)
    {
        var o = new MatchingOptions();
        switch (key)
        {
            case "SimilarityFloor":
                o.SimilarityFloor = value;
                break;
            case "SimilarityCeiling":
                o.SimilarityCeiling = value;
                break;
            case "MinConflictConfidence":
                o.MinConflictConfidence = value;
                break;
            case "ColourConflictFactor":
                o.ColourConflictFactor = value;
                break;
            case "SizeConflictFactor":
                o.SizeConflictFactor = value;
                break;
            case "ColourEvidenceMinConfidence":
                o.ColourEvidenceMinConfidence = value;
                break;
            default:
                o.RescoreBudget = TimeSpan.FromSeconds(value);
                break;
        }

        var result = _v.Validate(null, o);

        result.Failed.ShouldBeTrue();
        var name = key == "RescoreBudgetSeconds" ? "RescoreBudget" : key;
        result.Failures.ShouldContain(f => f.StartsWith($"Matching:{name} ", StringComparison.Ordinal));
        var text = value.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (text.Length > 2)
        {
            result.Failures.ShouldAllBe(f => !f.Contains(text, StringComparison.Ordinal));
        }
    }

    [Theory]
    [Trait("AC", "FEAT-032/US-1/S6")]
    [InlineData(0.90, 0.90)]
    [InlineData(0.95, 0.95)]
    [InlineData(0.97, 0.92)]
    public void FloorAtOrAboveCeiling_Fails_NamingTheFloorKey(double floor, double ceiling)
    {
        var result = _v.Validate(null, new MatchingOptions { SimilarityFloor = floor, SimilarityCeiling = ceiling });

        result.Failed.ShouldBeTrue();
        result.Failures.ShouldContain(f => f.StartsWith("Matching:SimilarityFloor must be lower than SimilarityCeiling", StringComparison.Ordinal));
        result.Failures.ShouldAllBe(f => !f.Contains("0.9", StringComparison.Ordinal) || f.Contains("from 0.9 to 0.97", StringComparison.Ordinal));
    }

    [Fact]
    [Trait("AC", "FEAT-032/US-1/S6")]
    public void EvidenceConfidenceEqualToTheMinimum_IsAllowed()
    {
        _v.Validate(null, new MatchingOptions { MinConflictConfidence = 0.7, ColourEvidenceMinConfidence = 0.7 }).Succeeded.ShouldBeTrue();
    }
}
