using System.Text.Json;
using AiAnalysis.Application.Matching;
using AiAnalysis.Domain;
using AiAnalysis.Evaluation;

namespace AiAnalysis.Evaluation.UnitTests;

/// <summary>FEAT-017 T30/T31 (US-12): the offline evaluation tool. Pure code, no file system state beyond a temporary file, no network.</summary>
public sealed class EvaluationToolTests
{
    private static readonly DateOnly _day = new(2026, 5, 1);

    private static EvalListing Listing(ListingKind kind, double[] vector, string author, int dayOffset = 0, double lat = 54.7, double lon = 25.3, SpeciesKind species = SpeciesKind.Dog) =>
        new(Guid.NewGuid(), kind, species, _day.AddDays(dayOffset), new GeoPoint(lat, lon), author, [.. vector.Select(v => (float)v)]);

    // A vector at an angle (radians) from the x axis: the cosine distance of two of them is 1 - cos(angle difference).
    private static double[] Angle(double radians) => [Math.Cos(radians), Math.Sin(radians)];

    // ---- metrics ----

    [Fact]
    [Trait("AC", "FEAT-017/US-12/S1")]
    public void Metrics_RecallAtK_HandMadeRankings()
    {
        var values = Metrics.Compute([1, 3, 7, null]);

        values.Queries.ShouldBe(4);
        values.RecallAt1.ShouldBe(0.25);
        values.RecallAt5.ShouldBe(0.5);
        values.RecallAt10.ShouldBe(0.75);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-12/S1")]
    public void Metrics_Mrr_KnownValue()
    {
        Metrics.Compute([1, 2, 4, null]).Mrr.ShouldBe((1 + 0.5 + 0.25 + 0) / 4);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-12/S1")]
    public void Metrics_NoQueries_ZeroNotNaN()
    {
        var values = Metrics.Compute([]);

        (values.Queries, values.RecallAt1, values.RecallAt5, values.RecallAt10, values.Mrr).ShouldBe((0, 0, 0, 0, 0));
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-12/S1")]
    public void Metrics_RankBeyondTen_CountsOnlyInMrr_AndRank5And10AreInclusive()
    {
        // Hand computed: ranks 5, 10, 11 and a miss. recall@5 = 1/4, recall@10 = 2/4, MRR = (1/5 + 1/10 + 1/11 + 0) / 4.
        var values = Metrics.Compute([5, 10, 11, null]);

        values.RecallAt1.ShouldBe(0);
        values.RecallAt5.ShouldBe(0.25);
        values.RecallAt10.ShouldBe(0.5);
        values.Mrr.ShouldBe((1.0 / 5 + 1.0 / 10 + 1.0 / 11) / 4, 1e-12);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-12/S1")]
    public void Metrics_AllFirst_IsOne_AllMissed_IsZero()
    {
        var perfect = Metrics.Compute([1, 1, 1]);
        (perfect.RecallAt1, perfect.RecallAt5, perfect.RecallAt10, perfect.Mrr).ShouldBe((1, 1, 1, 1));

        var none = Metrics.Compute([null, null]);
        (none.RecallAt1, none.RecallAt5, none.RecallAt10, none.Mrr).ShouldBe((0, 0, 0, 0));
    }

    // ---- ranking ----

    [Fact]
    [Trait("AC", "FEAT-017/US-12/S1")]
    public void Ranking_FiltersByBusinessRules_AndRanksFarAndLateByScore()
    {
        var lost = Listing(ListingKind.Lost, Angle(0), "a");
        var truth = Listing(ListingKind.Found, Angle(0.1), "b");
        var otherSpecies = Listing(ListingKind.Found, Angle(0), "c", species: SpeciesKind.Cat);
        var sameAuthor = Listing(ListingKind.Found, Angle(0), "a");
        var late = Listing(ListingKind.Found, Angle(0), "d", dayOffset: 90);
        var far = Listing(ListingKind.Found, Angle(0), "e", lat: 57);
        var beyondTheBound = Listing(ListingKind.Found, Angle(0), "f", dayOffset: 700, lat: 64);

        var ordered = Ranking.Candidates(lost, [far, truth, otherSpecies, sameAuthor, late, beyondTheBound], new MatchingOptions());

        // Nothing is cut at a fixed radius or window any more: the late (90 days) and the far (about 255 km) pair are ranked by their score.
        ordered.Select(entry => entry.ListingId).ShouldBe([truth.Id, late.Id, far.Id]);
        ordered.Select(entry => entry.Score).ShouldBe(ordered.Select(entry => entry.Score).OrderByDescending(score => score));
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-12/S1")]
    public void Ranking_RemovedTrueCounterpart_HasNoRank()
    {
        var lost = Listing(ListingKind.Lost, Angle(0), "a");
        var truth = Listing(ListingKind.Found, Angle(0), "a");
        var set = new LabelledSet([lost, truth], [new EvalPair(lost.Id, truth.Id)]);

        Ranking.Rank(set, Variants.Full()).Single().ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-12/S1")]
    public void Ranking_SimilarityOnly_LetsThePictureDecideOverSmallPlaceAndTimeGaps()
    {
        var lost = Listing(ListingKind.Lost, Angle(0), "a");
        var near = Listing(ListingKind.Found, Angle(0.5), "b");
        var farAndLate = Listing(ListingKind.Found, Angle(0.4), "c", dayOffset: 10, lat: 54.75);

        var ordered = Ranking.Candidates(lost, [near, farAndLate], Variants.SimilarityOnly().Options);

        ordered[0].ListingId.ShouldBe(farAndLate.Id);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-12/S1")]
    public void Ranking_Full_PrefersNearerAndCloserInTime()
    {
        var lost = Listing(ListingKind.Lost, Angle(0), "a");
        var near = Listing(ListingKind.Found, Angle(0.5), "b", dayOffset: 1);
        var farAndLate = Listing(ListingKind.Found, Angle(0.4), "c", dayOffset: 10, lat: 54.75);

        var ordered = Ranking.Candidates(lost, [near, farAndLate], Variants.Full().Options);

        ordered[0].ListingId.ShouldBe(near.Id);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-12/S1")]
    public void CosineDistance_KnownValues()
    {
        Ranking.CosineDistance([1, 0], [1, 0]).ShouldBe(0, 1e-9);
        Ranking.CosineDistance([1, 0], [0, 1]).ShouldBe(1, 1e-9);
        Ranking.CosineDistance([1, 0], [-1, 0]).ShouldBe(2, 1e-9);
        Ranking.CosineDistance([0, 0], [1, 0]).ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-12/S1")]
    public void Synthetic_KnownAnswer_FullBeatsSimilarityOnly()
    {
        // A constructed set: the decoy's picture is closer than the true counterpart's, but it is 15 km away and 20 days later (little for the mildest losses, a lot for the real ones).
        var lost = Listing(ListingKind.Lost, Angle(0), "a");
        var truth = Listing(ListingKind.Found, Angle(0.55), "b", dayOffset: 1, lat: 54.71);
        var decoy = Listing(ListingKind.Found, Angle(0.35), "c", dayOffset: 20, lat: 54.835);
        var set = new LabelledSet([lost, truth, decoy], [new EvalPair(lost.Id, truth.Id)]);

        var similarity = Metrics.Compute(Ranking.Rank(set, Variants.SimilarityOnly()));
        var full = Metrics.Compute(Ranking.Rank(set, Variants.Full()));

        similarity.RecallAt1.ShouldBe(0);
        full.RecallAt1.ShouldBe(1);
        full.Mrr.ShouldBeGreaterThan(similarity.Mrr);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-12/S1")]
    public void Synthetic_SameSeed_SameSet_AndTheFullFormulaWins()
    {
        var a = SyntheticSet.Generate(40, seed: 7);
        var b = SyntheticSet.Generate(40, seed: 7);
        var other = SyntheticSet.Generate(40, seed: 8);

        a.Listings.Select(l => (l.Id, l.OccurredOn, l.Location)).ShouldBe(b.Listings.Select(l => (l.Id, l.OccurredOn, l.Location)));
        a.Listings[0].Vector.ShouldBe(b.Listings[0].Vector);
        a.Listings[0].Id.ShouldNotBe(other.Listings[0].Id);
        a.Pairs.Count.ShouldBe(40);
        Metrics.Compute(Ranking.Rank(a, Variants.Full())).Mrr.ShouldBeGreaterThan(Metrics.Compute(Ranking.Rank(a, Variants.SimilarityOnly())).Mrr);
    }

    [Theory]
    [Trait("AC", "FEAT-017/US-12/S1")]
    [InlineData(0)]
    [InlineData(5001)]
    public void Synthetic_OutOfRange_IsRefused(int pairs)
    {
        Should.Throw<LabelledSetException>(() => SyntheticSet.Generate(pairs, 1));
    }

    // ---- loader ----

    private static string ValidJson(Guid? lost = null, Guid? found = null, string extraListingMember = "", string lostType = "Lost", string vector = "[1,0]")
    {
        var l = lost ?? Guid.Parse("11111111-1111-1111-1111-111111111111");
        var f = found ?? Guid.Parse("22222222-2222-2222-2222-222222222222");
        return $$"""
            {"listings":[
              {"id":"{{l}}","type":"{{lostType}}","species":"Dog","occurredOn":"2026-05-01","lat":54.7,"lon":25.3,"authorRef":"a","vector":{{vector}}{{extraListingMember}}},
              {"id":"{{f}}","type":"Found","species":"Dog","occurredOn":"2026-05-02","lat":54.71,"lon":25.31,"authorRef":"b","vector":[0.9,0.1]}],
             "pairs":[{"lostId":"{{l}}","foundId":"{{f}}"}]}
            """;
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-12/S3")]
    public void Loader_AcceptsValidSet()
    {
        var set = LabelledSet.Parse(ValidJson());

        set.Listings.Count.ShouldBe(2);
        set.Pairs.Single().ShouldBe(new EvalPair(Guid.Parse("11111111-1111-1111-1111-111111111111"), Guid.Parse("22222222-2222-2222-2222-222222222222")));
        set.Listings[0].Vector.ShouldBe([1f, 0f]);
    }

    [Theory]
    [Trait("AC", "FEAT-017/US-12/S1")]
    [Trait("AC", "FEAT-017/US-12/S3")]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("""{"listings":[],"pairs":[]}""")]
    public void Loader_RejectsBrokenInput(string json)
    {
        Should.Throw<LabelledSetException>(() => LabelledSet.Parse(json));
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-12/S3")]
    public void Loader_RejectsUnknownIdsSameTypePairsAndPersonalMembers()
    {
        var unknown = ValidJson().Replace("\"foundId\":\"22222222-2222-2222-2222-222222222222\"", "\"foundId\":\"33333333-3333-3333-3333-333333333333\"", StringComparison.Ordinal);
        var sameType = ValidJson(lostType: "Found");
        var wrongOrder = ValidJson().Replace("\"lostId\":\"11111111-1111-1111-1111-111111111111\",\"foundId\":\"22222222-2222-2222-2222-222222222222\"", "\"lostId\":\"22222222-2222-2222-2222-222222222222\",\"foundId\":\"11111111-1111-1111-1111-111111111111\"", StringComparison.Ordinal);

        Should.Throw<LabelledSetException>(() => LabelledSet.Parse(unknown)).Message.ShouldContain("does not exist");
        Should.Throw<LabelledSetException>(() => LabelledSet.Parse(sameType));
        Should.Throw<LabelledSetException>(() => LabelledSet.Parse(wrongOrder));
        foreach (var member in new[] { "email", "phone", "ownerName", "chipNumber", "contact", "title", "description" })
        {
            var error = Should.Throw<LabelledSetException>(() => LabelledSet.Parse(ValidJson(extraListingMember: $",\"{member}\":\"x\"")));
            error.Message.ShouldContain("personal data");
            error.Message.ShouldNotContain("\"x\"");
        }

        Should.Throw<LabelledSetException>(() => LabelledSet.Parse(ValidJson(extraListingMember: ",\"colour\":\"grey\"")));
    }

    [Theory]
    [Trait("AC", "FEAT-017/US-12/S3")]
    [InlineData("[1,\"x\"]")]
    [InlineData("[]")]
    [InlineData("[1,0,0]")]
    public void Loader_RejectsBadOrInconsistentVectors(string vector)
    {
        Should.Throw<LabelledSetException>(() => LabelledSet.Parse(ValidJson(vector: vector)));
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-12/S3")]
    public void Loader_RejectsDuplicateIds_BadDatesAndCoordinates()
    {
        var id = Guid.Parse("11111111-1111-1111-1111-111111111111");

        Should.Throw<LabelledSetException>(() => LabelledSet.Parse(ValidJson(lost: id, found: id)));
        Should.Throw<LabelledSetException>(() => LabelledSet.Parse(ValidJson().Replace("2026-05-01", "01.05.2026", StringComparison.Ordinal)));
        Should.Throw<LabelledSetException>(() => LabelledSet.Parse(ValidJson().Replace("\"lat\":54.7", "\"lat\":154.7", StringComparison.Ordinal)));
    }

    // ---- variants ----

    [Fact]
    [Trait("AC", "FEAT-017/US-12/S2")]
    public void Variants_BuiltInsAndFileParsing()
    {
        Variants.BuiltIn().Select(v => v.Name).ShouldBe(["similarity-only", "full"]);
        var mild = Variants.SimilarityOnly().Options;
        (mild.DistanceLossPerStep, mild.LateLossPerStep, mild.EarlyHalfLifeDays).ShouldBe((0.02, 0.02, 60));

        var custom = Variants.Parse("mine", """{"distanceLossPerStep":0.05,"storedMinScore":0.1}""");

        custom.Options.DistanceLossPerStep.ShouldBe(0.05);
        custom.Options.StoredMinScore.ShouldBe(0.1);
        custom.Options.TopK.ShouldBe(100);
        Should.Throw<LabelledSetException>(() => Variants.Parse("bad", """{"distanceLossPerStep":0.9}"""));
        Should.Throw<LabelledSetException>(() => Variants.Parse("bad", """{"unknownMember":1}"""));
        Should.Throw<LabelledSetException>(() => Variants.Parse("bad", "nope"));
    }

    // ---- report and program ----

    [Fact]
    [Trait("AC", "FEAT-017/US-12/S2")]
    public void Report_ComparisonTable_HasBothVariantsAndAllMetrics()
    {
        var table = ReportWriter.Table([("similarity-only", Metrics.Compute([2, 5])), ("full", Metrics.Compute([1, 1]))]);

        foreach (var word in new[] { "similarity-only", "full", "recall@1", "recall@5", "recall@10", "MRR", "queries" })
        {
            table.ShouldContain(word);
        }

        table.ShouldContain("1.000");
        var csv = ReportWriter.Csv([("a,b", Metrics.Compute([1]))]);
        csv.ShouldContain("variant,queries,recall_at_1,recall_at_5,recall_at_10,mrr");
        csv.ShouldContain("\"a,b\",1,1.000,1.000,1.000,1.000");
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-12/S2")]
    public void Program_Synthetic_PrintsBothVariants_ExitCode0()
    {
        using var output = new StringWriter();
        using var error = new StringWriter();

        var code = Program.Run(["--synthetic", "30", "--seed", "5"], output, error);

        code.ShouldBe(0);
        output.ToString().ShouldContain("similarity-only");
        output.ToString().ShouldContain("full");
        error.ToString().ShouldBeEmpty();
    }

    [Theory]
    [Trait("AC", "FEAT-017/US-12/S1")]
    [InlineData("--bogus")]
    [InlineData("--set")]
    [InlineData("--set", "missing-file-that-does-not-exist.json")]
    [InlineData("--synthetic", "abc")]
    [InlineData("--synthetic", "0")]
    public void Program_BadArguments_ExitCode2_NoStackTrace(params string[] args)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();

        var code = Program.Run(args, output, error);

        code.ShouldBe(2);
        error.ToString().ShouldStartWith("Error:");
        error.ToString().ShouldNotContain(" at ");
        error.ToString().ShouldNotContain("Exception");
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-12/S1")]
    public void Program_NeitherOrBothInputs_ExitCode2()
    {
        using var output = new StringWriter();
        using var error = new StringWriter();

        Program.Run([], output, error).ShouldBe(2);
        Program.Run(["--set", "a.json", "--synthetic", "5"], output, error).ShouldBe(2);
        Program.Run(["--help"], output, error).ShouldBe(0);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-12/S2")]
    public void Program_SetFileAndCsv_RoundTrip()
    {
        var directory = Path.Combine(Path.GetTempPath(), "eval-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var set = Path.Combine(directory, "set.json");
            var csv = Path.Combine(directory, "out.csv");
            File.WriteAllText(set, ValidJson());
            using var output = new StringWriter();
            using var error = new StringWriter();

            var code = Program.Run(["--set", set, "--csv", csv], output, error);

            code.ShouldBe(0);
            File.ReadAllText(csv).ShouldContain("full,1,1.000");
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-12/S3")]
    public void Tool_HasNoReferenceToInfrastructureOrAzure()
    {
        var references = typeof(Program).Assembly.GetReferencedAssemblies().Select(name => name.Name ?? string.Empty).ToList();

        references.ShouldNotContain(name => name.Contains("Infrastructure", StringComparison.OrdinalIgnoreCase));
        references.ShouldNotContain(name => name.StartsWith("Azure", StringComparison.OrdinalIgnoreCase));
        references.ShouldNotContain(name => name.StartsWith("Microsoft.Data.SqlClient", StringComparison.OrdinalIgnoreCase));
        references.ShouldNotContain(name => name.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.OrdinalIgnoreCase));
        references.ShouldNotContain(name => name.StartsWith("Anthropic", StringComparison.OrdinalIgnoreCase));
        references.ShouldNotContain("AiAnalysis.Functions");
        references.ShouldContain("AiAnalysis.Application");
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-12/S3")]
    public void Tool_IsNotPackableAndNoServiceReferencesIt()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "AIAnimalFind.slnx")))
        {
            root = root.Parent;
        }

        root.ShouldNotBeNull();
        File.ReadAllText(Path.Combine(root.FullName, "tools", "AiAnalysis.Evaluation", "AiAnalysis.Evaluation.csproj")).ShouldContain("<IsPackable>false</IsPackable>");
        foreach (var project in Directory.EnumerateFiles(Path.Combine(root.FullName, "src"), "*.csproj", SearchOption.AllDirectories))
        {
            File.ReadAllText(project).ShouldNotContain("AiAnalysis.Evaluation");
        }

        _ = JsonDocument.Parse("{}");
    }
}
