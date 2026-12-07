using AiAnalysis.Application.Chain;
using AiAnalysis.Application.Matching;
using AiAnalysis.Evaluation;

namespace AiAnalysis.UnitTests.Matching;

/// <summary>
/// FEAT-032 T13: the acceptance numbers of the K1 calibration of the shipped text (label-free, version 2) at the shipped defaults, computed from the committed
/// vector-free fixture (no database, no Azure). A regression guard: a change of the text, the scale or the conflict rule that moves these numbers must be a decision.
/// </summary>
public sealed class K1CalibrationTests
{
    private static readonly K1Data _data = K1Data.FromFixtureJson(File.ReadAllText(Path.Combine(RepositoryRoot(), "tests", "AiAnalysis.UnitTests", "Matching", "Fixtures", "k1-calibration.json")));

    private static readonly K1Row _row = K1Evaluation.Evaluate("shipped", _data, new MatchingOptions());

    [Fact]
    [Trait("AC", "FEAT-032/US-1")]
    public void Defaults_AreTheChosenPoint_ForTheShippedText()
    {
        var options = new MatchingOptions();

        (options.SimilarityFloor, options.SimilarityCeiling, options.MinConflictConfidence, options.ColourConflictFactor, options.SizeConflictFactor).ShouldBe((0.72, 0.90, 0.7, 0.5, 0.7));
        new MatchingOptionsValidator().Validate(null, options).Succeeded.ShouldBeTrue();
        _data.Variant.ShouldBe("v2");
        _data.TextVersion.ShouldBe(EmbeddingText.Version);
        (_row.TruePairs, _row.UnrelatedPairs).ShouldBe((20, 520));
    }

    [Fact]
    [Trait("AC", "FEAT-032/US-1")]
    public void C1_Top5_IsAtLeast085()
    {
        _row.C1.ShouldBeTrue();
        _row.Top5Full.ShouldBe(0.9, 1e-9);
        _row.Top5Cosine.ShouldBe(0.9, 1e-9);
    }

    [Fact]
    [Trait("AC", "FEAT-032/US-1")]
    public void C2_C3_UnrelatedPairs_AreLow()
    {
        _row.UnrelatedMedianPercent.ShouldBeLessThanOrEqualTo(10);
        _row.UnrelatedShareAtLeast30.ShouldBeLessThan(0.10);
        _row.UnrelatedTiers.AtLeast30.ShouldBe(45);
        _row.UnrelatedTiers.Total.ShouldBe(520);
    }

    [Fact]
    [Trait("AC", "FEAT-032/US-1")]
    public void C4_ReportedPair_IsBelow30Percent_AndHasNoSimilarReason()
    {
        _row.C4.ShouldBeTrue();
        _row.ReportedPercent.ShouldBe(0);
        _row.ReportedHasSimilar.ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-032/US-1")]
    public void C5_NearIdenticalPair_IsAtLeast90Percent()
    {
        _row.NearIdenticalPercent.ShouldBeGreaterThanOrEqualTo(90);
    }

    [Fact]
    [Trait("AC", "FEAT-032/US-2")]
    public void C6_AtMostOneTruePair_IsPenalised()
    {
        _row.PenalisedTrue.ShouldBeLessThanOrEqualTo(1);
        _row.PenalisedTrue.ShouldBe(1);
        _row.PenalisedUnrelated.ShouldBe(85);
    }

    [Fact]
    [Trait("AC", "FEAT-032/US-3")]
    public void C7_NearTruePairs_AreInTierZero_AndTheTiersAreCounted()
    {
        _row.NearTrueCount.ShouldBe(15);
        _row.NearTrueShareAtLeast30.ShouldBeGreaterThanOrEqualTo(0.70);
        _row.TrueAtLeast80.ShouldBe(9);
        _row.TrueTiers.ShouldBe(new TierCounts(16, 2, 0, 0, 2));
        _row.UnrelatedTiers.ShouldBe(new TierCounts(45, 25, 27, 9, 414));
        _row.AllHold.ShouldBeTrue(_row.Failing);
    }

    [Fact]
    [Trait("AC", "FEAT-032/US-3")]
    public void EmailLine_Is70_BecauseFewerThanTenTruePairsReach80()
    {
        K1Evaluation.EmailLine(_data, new MatchingOptions()).ShouldBe((70, false));
    }

    [Fact]
    [Trait("AC", "FEAT-032/US-1")]
    public void TheFixedRule_PicksTheShippedPoint_AndTheVariantFileAgrees()
    {
        var calibrated = K1Calibration.Calibrate(_data);

        var chosen = calibrated.Chosen.ShouldNotBeNull();
        K1Scale.Of(chosen.Options).ShouldBe(K1Scale.Of(new MatchingOptions()));
        calibrated.Grid.Count(row => row.AllHold).ShouldBe(27);
        File.ReadAllText(Path.Combine(RepositoryRoot(), "tools", "AiAnalysis.Evaluation", "variants", "text-v2.json")).ShouldContain("\"similarityFloor\": 0.72");
    }

    private static string RepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "AIAnimalFind.slnx")))
            {
                return directory.FullName;
            }
        }

        throw new InvalidOperationException("The repository root was not found.");
    }
}
