using System.Text.RegularExpressions;
using AiAnalysis.Application.Matching;
using AiAnalysis.Domain;

namespace AiAnalysis.Evaluation.UnitTests;

/// <summary>FEAT-032 T11: the K1 evaluation, the calibration grid, the fixture and the traits of a labelled set (a tiny synthetic K1).</summary>
public sealed partial class K1EvaluationTests
{
    private static ConflictTraits Plain => new(AnimalSize.Medium, 0.9, [new ColourTrait("white", 0.9)]);

    /// <summary>Six Lost listings with their true Found listing and four distractor Found listings; every pair is 500 m and one day apart.</summary>
    private static K1Data Synthetic(double trueBase = 0.90, double wrongBase = 0.62, double wrongStep = 0.02, int pairCount = 6)
    {
        var listings = new List<K1Listing>();
        var pairs = new List<K1Pair>();
        for (var i = 1; i <= pairCount; i++)
        {
            listings.Add(new K1Listing($"P{i}L", ListingKind.Lost, Plain));
        }

        for (var i = 1; i <= pairCount; i++)
        {
            listings.Add(new K1Listing($"P{i}F", ListingKind.Found, Plain));
        }

        for (var i = 1; i <= 4; i++)
        {
            listings.Add(new K1Listing($"D{i}", ListingKind.Found, Plain));
        }

        for (var i = 1; i <= pairCount; i++)
        {
            var found = listings.Where(listing => listing.Kind == ListingKind.Found).ToList();
            for (var j = 0; j < found.Count; j++)
            {
                var isTrue = found[j].Ref == $"P{i}F";
                var cosine = isTrue ? trueBase + (0.01 * (i % 5)) : wrongBase + (wrongStep * (((i * 7) + (j * 3)) % 9));
                pairs.Add(new K1Pair($"P{i}L", found[j].Ref, K1Data.RoundCosine(cosine), 500, 1, isTrue));
            }
        }

        return new K1Data("synthetic", 1, listings, pairs, null);
    }

    // ---- statistics ----

    [Fact]
    [Trait("AC", "FEAT-032/US-1/S1")]
    public void Auc_HandMade_AndTiesCountHalf()
    {
        K1Evaluation.Auc([3, 4], [1, 2]).ShouldBe(1);
        K1Evaluation.Auc([1, 2], [3, 4]).ShouldBe(0);
        K1Evaluation.Auc([1, 3], [2]).ShouldBe(0.5);
        K1Evaluation.Auc([2], [2]).ShouldBe(0.5);
        K1Evaluation.Auc([], [1]).ShouldBe(0);
    }

    [Fact]
    [Trait("AC", "FEAT-032/US-1/S1")]
    public void Percentile_Interpolates_AndEmptyIsZero()
    {
        K1Evaluation.Percentile([1, 2, 3, 4], 0.5).ShouldBe(2.5);
        K1Evaluation.Percentile([10, 20], 0.9).ShouldBe(19, 1e-12);
        K1Evaluation.Percentile([7], 0.9).ShouldBe(7);
        K1Evaluation.Percentile([], 0.5).ShouldBe(0);
    }

    // ---- evaluation ----

    [Fact]
    [Trait("AC", "FEAT-032/US-1/S1")]
    public void Evaluate_OldScale_ShowsTheProblem_AndTheCalibratedScaleFixesIt()
    {
        var data = Synthetic();

        var old = K1Evaluation.Evaluate("old", data, K1Evaluation.OldDefaults());
        var calibrated = K1Evaluation.Evaluate("new", data, K1Calibration.Options(0.75, 0.95, 0.8, 0.5));

        old.UnrelatedMedianPercent.ShouldBeGreaterThan(50);
        old.C2.ShouldBeFalse();
        calibrated.UnrelatedMedianPercent.ShouldBeLessThanOrEqualTo(10);
        calibrated.C2.ShouldBeTrue();
        calibrated.Auc.ShouldBe(1);
        calibrated.Top5Full.ShouldBe(1);
        calibrated.TruePairs.ShouldBe(6);
        calibrated.UnrelatedPairs.ShouldBe(6 * 9);
    }

    [Fact]
    [Trait("AC", "FEAT-032/US-2/S10")]
    public void Evaluate_CountsPenalisedTrueAndDistractorPairs()
    {
        var data = Synthetic();
        var black = new ConflictTraits(AnimalSize.Medium, 0.95, [new ColourTrait("black", 0.95)]);
        var listings = data.Listings.Select(listing => listing.Ref is "P1L" or "D2" ? listing with { Traits = black } : listing).ToList();
        var changed = data with { Listings = listings };

        var row = K1Evaluation.Evaluate("conflict", changed, K1Calibration.Options(0.75, 0.95, 0.8, 0.5));

        // P1L is black, every white Found listing conflicts with it; D2 is black, every white Lost listing conflicts with it (P1L-D2 agree).
        row.PenalisedTrue.ShouldBe(1);
        row.PenalisedUnrelated.ShouldBeGreaterThan(0);
        row.PenalisedDistractors.ShouldBeGreaterThan(0);
        row.C6.ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-032/US-1/S1")]
    public void EmailLine_KeepsEighty_WhenHalfTheTruePairsReachIt_ElseTheHighestSafeMultipleOfFive()
    {
        var data = Synthetic(pairCount: 12);

        // With the old scale every true pair is shown above 80 percent.
        K1Evaluation.EmailLine(data, K1Evaluation.OldDefaults()).ShouldBe((80, true));

        // A steep scale (floor 0.85, ceiling 0.97): true cosines 0.90 to 0.94 give 41 to 75 percent, so the line falls to a lower multiple of five
        // that ten true pairs reach and almost no unrelated pair reaches.
        var (line, kept) = K1Evaluation.EmailLine(data, K1Calibration.Options(0.85, 0.97, 0.8, 0.5));
        kept.ShouldBeFalse();
        line.ShouldNotBeNull().ShouldBeLessThan(80);
        (line % 5).ShouldBe(0);

        // Nobody reaches anything: no line.
        K1Evaluation.EmailLine(Synthetic(trueBase: 0.5, wrongBase: 0.5, wrongStep: 0, pairCount: 12), K1Calibration.Options(0.85, 0.97, 0.8, 0.5)).Line.ShouldBeNull();
    }

    // ---- calibration ----

    [Fact]
    [Trait("AC", "FEAT-032/US-1/S1")]
    public void Calibrate_FindsAFeasiblePoint_WithTheObjective_AndTwoRunsAreEqual()
    {
        var data = Synthetic();

        var first = K1Calibration.Calibrate(data);
        var second = K1Calibration.Calibrate(data);

        first.Grid.Count.ShouldBe(16 * 8);
        var chosen = first.Chosen.ShouldNotBeNull();
        chosen.AllHold.ShouldBeTrue();
        chosen.Options.SimilarityFloor.ShouldBeInRange(0.70, 0.85);
        chosen.Options.SimilarityCeiling.ShouldBeInRange(0.90, 0.97);
        first.Grid.Where(row => row.AllHold).Max(row => row.TrueAtLeast80).ShouldBe(chosen.TrueAtLeast80);
        first.ConfidenceRows.Count.ShouldBe(3);
        first.ConfidenceNote.ShouldContain("too few confident conflicts");
        chosen.Options.MinConflictConfidence.ShouldBe(0.8);

        // Determinism: the same numbers, field by field, and the same CSV and report text.
        second.Grid.ShouldBe(first.Grid);
        second.Chosen.ShouldBe(first.Chosen);
        K1Calibration.GridCsv(second.Grid).ShouldBe(K1Calibration.GridCsv(first.Grid));
        K1ReportWriter.Report(data, [first.Chosen!], first).ShouldBe(K1ReportWriter.Report(data, [second.Chosen!], second));
    }

    [Fact]
    [Trait("AC", "FEAT-032/US-1/S1")]
    public void Calibrate_NoPointMeetsTheCriteria_ChoosesNothing_AndSaysSo()
    {
        // Wrong pairs are as similar as the true ones: nothing separates them.
        var data = Synthetic(trueBase: 0.80, wrongBase: 0.80, wrongStep: 0.0);

        var result = K1Calibration.Calibrate(data);

        result.Chosen.ShouldBeNull();
        K1ReportWriter.Report(data, [K1Evaluation.Evaluate("old", data, K1Evaluation.OldDefaults())], result).ShouldContain("NO FEASIBLE POINT");
    }

    [Fact]
    [Trait("AC", "FEAT-032/US-1/S1")]
    public void Calibrate_ConfidenceFollowsTheLowestOneThatKeepsTheCriteria_WhenTheConflictsDiffer()
    {
        // Every Lost listing of the true pairs is confidently (0.85) black against white Found distractors: only 0.7 and 0.8 raise the conflicts.
        var data = Synthetic();
        var weak = new ConflictTraits(AnimalSize.Medium, 0.9, [new ColourTrait("black", 0.75)]);
        var changed = data with { Listings = [.. data.Listings.Select(listing => listing.Kind == ListingKind.Found && listing.Ref.StartsWith('D') ? listing with { Traits = weak } : listing)] };

        var result = K1Calibration.Calibrate(changed);

        result.Chosen.ShouldNotBeNull();
        result.Chosen.Options.MinConflictConfidence.ShouldBe(0.7);
        result.ConfidenceNote.ShouldContain("0.7");
    }

    // ---- fixture ----

    [Fact]
    [Trait("AC", "FEAT-032/NFR-Reproducibility")]
    public void Fixture_RoundTrips_HasLfEndingsAndAsciiOnly_AndNoGuidOrVector()
    {
        var data = Synthetic() with { Reported = new K1Pair("P1L", "D1", 0.771, 319, 1, false) };

        var json = data.ToFixtureJson();
        var back = K1Data.FromFixtureJson(json);

        back.Variant.ShouldBe("synthetic");
        back.Pairs.ShouldBe(data.Pairs);
        back.Listings.Select(listing => (listing.Ref, listing.Kind)).ShouldBe(data.Listings.Select(listing => (listing.Ref, listing.Kind)));
        back.Reported.ShouldBe(data.Reported);
        json.ShouldNotContain("\r");
        json.All(character => character < 128).ShouldBeTrue();
        GuidLike().IsMatch(json).ShouldBeFalse();
        json.ShouldNotContain("vector", Case.Insensitive);
        json.ShouldNotContain("lat", Case.Insensitive);
        json.ShouldNotContain("title", Case.Insensitive);
        K1Evaluation.Evaluate("x", back, K1Evaluation.OldDefaults()).ShouldBe(K1Evaluation.Evaluate("x", data, K1Evaluation.OldDefaults()));
    }

    [Fact]
    [Trait("AC", "FEAT-032/NFR-Reproducibility")]
    public void Fixture_Invalid_IsRefused()
    {
        Should.Throw<LabelledSetException>(() => K1Data.FromFixtureJson("nope"));
        Should.Throw<LabelledSetException>(() => K1Data.FromFixtureJson("{\"variant\":\"v\",\"textVersion\":1}"));
        Should.Throw<LabelledSetException>(() => K1Data.FromFixtureJson("{\"variant\":\"v\",\"textVersion\":1,\"listings\":[],\"pairs\":[],\"vector\":[1]}"));
    }

    [GeneratedRegex("[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}")]
    private static partial Regex GuidLike();

    // ---- traits in the labelled set ----

    private static string SetJson(string lostExtra = "", string foundExtra = "", string setExtra = "") => $$"""
        {{{setExtra}}
          "listings":[
            {"id":"11111111-1111-1111-1111-111111111111","type":"Lost","species":"Dog","occurredOn":"2026-05-01","lat":54.7,"lon":25.3,"authorRef":"a","vector":[1,0]{{lostExtra}}},
            {"id":"22222222-2222-2222-2222-222222222222","type":"Found","species":"Dog","occurredOn":"2026-05-02","lat":54.7,"lon":25.3,"authorRef":"b","vector":[0.9,0.1]{{foundExtra}}}
          ],
          "pairs":[{"lostId":"11111111-1111-1111-1111-111111111111","foundId":"22222222-2222-2222-2222-222222222222"}]
        }
        """;

    [Fact]
    [Trait("AC", "FEAT-032/US-2")]
    public void Set_WithTraitsAndRefs_IsParsed()
    {
        var set = LabelledSet.Parse(SetJson(
            ",\"ref\":\"P1L\",\"traits\":{\"size\":\"Small\",\"sizeConfidence\":0.9,\"colours\":[{\"value\":\"white\",\"confidence\":0.97},{\"value\":\"black\",\"confidence\":0.6,\"alternative\":true}]}",
            ",\"ref\":\"P1F\",\"traits\":{\"colours\":[]}",
            "\"textVersion\":2,\"reported\":{\"lostId\":\"11111111-1111-1111-1111-111111111111\",\"foundId\":\"22222222-2222-2222-2222-222222222222\"},"));

        var lost = set.Listings[0];
        lost.Ref.ShouldBe("P1L");
        lost.Traits.ShouldNotBeNull().Size.ShouldBe(AnimalSize.Small);
        lost.Traits.SizeConfidence.ShouldBe(0.9);
        lost.Traits.Colours.Select(colour => (colour.Value, colour.Confidence, colour.IsAlternative)).ShouldBe([("white", 0.97, false), ("black", 0.6, true)]);
        set.Listings[1].Traits.ShouldNotBeNull().Size.ShouldBeNull();
        set.TextVersion.ShouldBe(2);
        set.Reported.ShouldNotBeNull();
    }

    [Theory]
    [Trait("AC", "FEAT-032/US-2")]
    [InlineData(",\"traits\":{\"size\":\"Huge\",\"sizeConfidence\":0.9}")]
    [InlineData(",\"traits\":{\"size\":\"Small\"}")]
    [InlineData(",\"traits\":{\"size\":\"Small\",\"sizeConfidence\":1.5}")]
    [InlineData(",\"traits\":{\"colours\":[{\"value\":\"white\"}]}")]
    [InlineData(",\"traits\":{\"colours\":[{\"value\":\"white\",\"confidence\":0.9,\"alternative\":\"yes\"}]}")]
    [InlineData(",\"traits\":{\"colours\":[{\"value\":\"white\",\"confidence\":0.9,\"note\":\"x\"}]}")]
    [InlineData(",\"traits\":{\"breed\":\"x\"}")]
    [InlineData(",\"ref\":\"not a label\"")]
    [InlineData(",\"ref\":\"averyveryverylonglabel\"")]
    public void Set_InvalidTraitsOrRef_AreRefused(string extra)
    {
        Should.Throw<LabelledSetException>(() => LabelledSet.Parse(SetJson(extra)));
    }

    [Theory]
    [Trait("AC", "FEAT-032/US-2")]
    [InlineData(",\"traits\":{\"size\":\"Small\",\"sizeConfidence\":0.9,\"ownerName\":\"x\"}")]
    [InlineData(",\"description\":\"a brown dog\"")]
    [InlineData(",\"traits\":{\"colours\":[{\"value\":\"white\",\"confidence\":0.9,\"title\":\"x\"}]}")]
    public void Set_PersonalLookingMembers_AreRefusedEvenInsideTraits(string extra)
    {
        var exception = Should.Throw<LabelledSetException>(() => LabelledSet.Parse(SetJson(extra)));

        exception.Message.ShouldNotContain("brown dog");
    }

    [Fact]
    [Trait("AC", "FEAT-032/US-2")]
    public void K1Data_FromASetWithoutRefsOrTraits_IsRefused()
    {
        Should.Throw<LabelledSetException>(() => K1Data.From(LabelledSet.Parse(SetJson()), "v1"));
    }

    // ---- the program ----

    [Fact]
    [Trait("AC", "FEAT-032/NFR-Reproducibility")]
    public void Program_FixtureReportAndCalibrate_TwoRunsPrintTheSame_AndNoFeasiblePointExitsThree()
    {
        var directory = Directory.CreateTempSubdirectory("k1-eval-");
        try
        {
            var good = Path.Combine(directory.FullName, "good.json");
            var bad = Path.Combine(directory.FullName, "bad.json");
            var variant = Path.Combine(directory.FullName, "variant.json");
            File.WriteAllText(good, Synthetic().ToFixtureJson());
            File.WriteAllText(bad, Synthetic(trueBase: 0.80, wrongBase: 0.80, wrongStep: 0.0).ToFixtureJson());

            string Run(out int code, params string[] args)
            {
                var output = new StringWriter();
                code = Program.Run(args, output, new StringWriter());
                return output.ToString();
            }

            var first = Run(out var code1, "--fixture", good, "--calibrate", "--variant-out", variant);
            var second = Run(out var code2, "--fixture", good, "--calibrate");
            Run(out var codeReport, "--fixture", good, "--report", "--variant", variant);
            var refused = Run(out var codeBad, "--fixture", bad, "--calibrate", "--variant-out", Path.Combine(directory.FullName, "none.json"));

            (code1, code2, codeReport).ShouldBe((0, 0, 0));
            second.ShouldBe(first);
            first.ShouldContain("chosen:");
            File.ReadAllText(variant).ShouldContain("\"similarityFloor\"");
            File.ReadAllText(variant).ShouldNotContain("\r");
            codeBad.ShouldBe(Program.NoFeasiblePoint);
            refused.ShouldContain("NO FEASIBLE POINT");
            File.Exists(Path.Combine(directory.FullName, "none.json")).ShouldBeFalse();
        }
        finally
        {
            directory.Delete(true);
        }
    }

    [Theory]
    [Trait("AC", "FEAT-032/NFR-Reproducibility")]
    [InlineData("--report")]
    [InlineData("--fixture", "x.json", "--set", "y.json")]
    [InlineData("--fixture", "x.json", "--synthetic", "5")]
    [InlineData("--synthetic", "5", "--variant-out", "v.json")]
    public void Program_K1ArgumentsThatDoNotFit_AreRefusedWithOneLine(params string[] args)
    {
        var error = new StringWriter();

        Program.Run(args, new StringWriter(), error).ShouldBe(Program.BadInput);

        error.ToString().ShouldStartWith("Error:");
    }
}
