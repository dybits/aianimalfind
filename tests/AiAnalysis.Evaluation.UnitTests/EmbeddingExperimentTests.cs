using System.Text.Json;
using AiAnalysis.Application.Abstractions;
using AiAnalysis.Application.Chain;
using AiAnalysis.Domain;
using AiAnalysis.EmbeddingExperiment;
using AiAnalysis.Evaluation;
using Moq;
using ExperimentProgram = AiAnalysis.EmbeddingExperiment.Program;

namespace AiAnalysis.Evaluation.UnitTests;

/// <summary>FEAT-032 T11: the K1 embedding experiment, offline (a fake embedder; the Azure provider is never created).</summary>
public sealed class EmbeddingExperimentTests : IDisposable
{
    private static readonly Guid _lost = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid _found = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly Guid _reported = Guid.Parse("33333333-3333-3333-3333-333333333333");

    // Read at run time: the hash comparison exists only for the labelled text of version 1.
    private static readonly int _textVersion = EmbeddingText.Version;

    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("k1-exp-");

    public void Dispose() => _directory.Delete(true);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Export(bool wrongHash = false)
    {
        string Hash(string breed, string colour, string facts) =>
            wrongHash ? new string('0', 64) : Convert.ToHexString(EmbeddingText.Hash(EmbeddingText.Build(Traits(breed, colour), facts)));

        return $$"""
            [
              {"id":"{{_lost}}","listingType":1,"species":1,"occurredOn":"2026-11-28","lat":54.68,"lon":25.28,"authorRef":"aa",
               "detectedSpecies":1,"speciesConfidence":0.99,"breedGuess":"terrier","breedConfidence":0.8,"size":1,"sizeConfidence":0.9,"collar":1,"collarConfidence":0.9,
               "markings":"none","markingsConfidence":0.7,"description":"A white dog.","authorFacts":"torn ear","traitsHash":"{{Hash("terrier", "white", "torn ear")}}",
               "colours":[{"ordinal":0,"colour":"white","confidence":0.97,"isAlternative":false}]},
              {"id":"{{_found}}","listingType":2,"species":1,"occurredOn":"2026-11-29","lat":54.69,"lon":25.28,"authorRef":"bb",
               "detectedSpecies":1,"speciesConfidence":0.99,"breedGuess":"mixed","breedConfidence":0.3,"size":2,"sizeConfidence":0.8,"collar":2,"collarDescription":"red collar","collarConfidence":0.9,
               "markings":"none","markingsConfidence":0.7,"description":"A brown dog.","authorFacts":null,"traitsHash":"{{Hash("mixed", "brown", "")}}",
               "colours":[{"ordinal":1,"colour":"tan","confidence":0.5,"isAlternative":false},{"ordinal":0,"colour":"brown","confidence":0.85,"isAlternative":false}]},
              {"id":"{{_reported}}","listingType":1,"species":1,"occurredOn":"2026-12-04","lat":54.68,"lon":25.27,"authorRef":"cc",
               "detectedSpecies":1,"speciesConfidence":0.99,"size":null,"description":"","authorFacts":null,
               "colours":[]}
            ]
            """;
    }

    private static MergedTraits Traits(string breed, string colour) => new(
        new TraitValue<SpeciesKind>(SpeciesKind.Dog, 0.99),
        new TraitValue<string>(breed, 0.8),
        breed == "terrier" ? [new ColourTrait(colour, 0.97)] : [new ColourTrait("brown", 0.85), new ColourTrait("tan", 0.5)],
        new TraitValue<AnimalSize>(breed == "terrier" ? AnimalSize.Small : AnimalSize.Medium, 0.9),
        new TraitValue<string>("none", 0.7),
        new TraitValue<CollarState>(breed == "terrier" ? CollarState.No : CollarState.Yes, 0.9),
        breed == "terrier" ? null : "red collar",
        breed == "terrier" ? "A white dog." : "A brown dog.",
        [],
        0);

    private const string K1Listings = """
        {
          "P1L": {"ref":"P1L","pair":1,"type":"Lost","photo":"x","acc":0,"lat":1,"lon":2,"date":"2026-11-28","id":"11111111-1111-1111-1111-111111111111"},
          "P1F": {"ref":"P1F","pair":1,"type":"Found","photo":"y","acc":1,"lat":1,"lon":2,"date":"2026-11-29","id":"22222222-2222-2222-2222-222222222222"}
        }
        """;

    private static Mock<ITextEmbeddingProvider> Embedder()
    {
        var embedder = new Mock<ITextEmbeddingProvider>();
        embedder.SetupGet(e => e.ModelId).Returns("fake");
        embedder.Setup(e => e.EmbedAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns<string, CancellationToken>((text, _) => Task.FromResult(new float[] { 1, text.Length % 7, 0.5f }));
        return embedder;
    }

    // ---- reading ----

    [Fact]
    [Trait("AC", "FEAT-032/US-1/S1")]
    public void ExportReader_RebuildsTheMergedTraits_InColourOrder()
    {
        var export = ExportReader.Parse(Export());

        export.Count.ShouldBe(3);
        var found = export.Single(listing => listing.Id == _found);
        found.Kind.ShouldBe(ListingKind.Found);
        found.Traits.Colours.Select(colour => colour.Value).ShouldBe(["brown", "tan"]);
        found.Traits.Size!.Value.ShouldBe(AnimalSize.Medium);
        found.Traits.CollarDescription.ShouldBe("red collar");
        export.Single(listing => listing.Id == _reported).Traits.Size.ShouldBeNull();
        export.Single(listing => listing.Id == _lost).AuthorFacts.ShouldBe("torn ear");
    }

    [Theory]
    [Trait("AC", "FEAT-032/US-1/S1")]
    [InlineData("nope")]
    [InlineData("{}")]
    [InlineData("[{\"id\":\"x\"}]")]
    [InlineData("[{\"id\":\"11111111-1111-1111-1111-111111111111\",\"listingType\":9,\"species\":1,\"occurredOn\":\"2026-11-28\",\"lat\":1,\"lon\":1,\"authorRef\":\"a\"}]")]
    public void ExportReader_InvalidInput_IsRefused(string json)
    {
        Should.Throw<ExperimentException>(() => ExportReader.Parse(json));
    }

    // ---- running ----

    [Fact]
    [Trait("AC", "FEAT-032/US-1/S1")]
    public async Task Runner_BuildsTheBranchsOwnText_ComparesTheStoredHash_AndEmbedsEveryListingOnce()
    {
        var embedder = Embedder();
        var output = new StringWriter();
        var runner = new ExperimentRunner(embedder.Object, output);
        var labels = K1Files.ReadLabels(K1Listings);

        var (set, result) = await runner.RunAsync(ExportReader.Parse(Export()), labels, _reported, "P1F", "P1L", Ct);

        result.Listings.ShouldBe(3);
        result.EmbeddingCalls.ShouldBe(3);
        embedder.Verify(e => e.EmbedAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Exactly(3));
        if (_textVersion == 1)
        {
            (result.HashChecked, result.HashMatched).ShouldBe((2, 2));
        }
        else
        {
            result.HashChecked.ShouldBe(0);
        }

        output.ToString().ShouldContain("text of P1L");
        var written = set.ShouldNotBeNull();
        written.Pairs.ShouldHaveSingleItem();
        written.Reported.ShouldNotBeNull().LostId.ShouldBe(_reported);
        written.TextVersion.ShouldBe(EmbeddingText.Version);
        written.Listings.Select(listing => listing.Ref).ShouldBe(["P1L", "P1F", "R1L"]);
        written.Listings[0].Traits!.Size.ShouldBe(AnimalSize.Small);
        written.Listings[1].Traits!.Colours.Select(colour => colour.Value).ShouldBe(["brown", "tan"]);
    }

    [Fact]
    [Trait("AC", "FEAT-032/US-1/S1")]
    public async Task Runner_DryRun_MakesNoEmbeddingCall_AndNoSet()
    {
        var runner = new ExperimentRunner(null, new StringWriter());

        var (set, result) = await runner.RunAsync(ExportReader.Parse(Export(wrongHash: true)), K1Files.ReadLabels(K1Listings), _reported, "P1F", null, Ct);

        set.ShouldBeNull();
        result.EmbeddingCalls.ShouldBe(0);
        result.HashMatched.ShouldBe(0);
    }

    [Fact]
    [Trait("AC", "FEAT-032/US-1/S1")]
    public async Task Runner_AnUnlabelledListingOrAMissingOne_IsRefused()
    {
        var runner = new ExperimentRunner(null, new StringWriter());

        // The reported listing has no label here.
        await Should.ThrowAsync<ExperimentException>(() => runner.RunAsync(ExportReader.Parse(Export()), K1Files.ReadLabels(K1Listings), null, null, null, Ct));

        // A K1 listing is missing from the export.
        // Line-ending neutral: the raw literal follows the checkout (CRLF on Windows).
        var labels = K1Files.ReadLabels(K1Listings.ReplaceLineEndings("\n").Replace("}\n}", "},\n\"P2L\": {\"ref\":\"P2L\",\"pair\":2,\"type\":\"Lost\",\"id\":\"44444444-4444-4444-4444-444444444444\"}\n}", StringComparison.Ordinal));
        await Should.ThrowAsync<ExperimentException>(() => runner.RunAsync(ExportReader.Parse(Export()), labels, _reported, "P1F", null, Ct));
    }

    [Fact]
    [Trait("AC", "FEAT-032/NFR-Reproducibility")]
    public async Task Program_WritesTheSetAndTheFixture_TheSetParses_AndTheFixtureHoldsNoGuidOrVector()
    {
        var export = Path.Combine(_directory.FullName, "export.json");
        var k1 = Path.Combine(_directory.FullName, "listings.json");
        var set = Path.Combine(_directory.FullName, "set.json");
        var fixture = Path.Combine(_directory.FullName, "fixture.json");
        await File.WriteAllTextAsync(export, Export(), Ct);
        await File.WriteAllTextAsync(k1, K1Listings, Ct);
        var output = new StringWriter();
        var error = new StringWriter();

        var code = await ExperimentProgram.RunAsync(
            ["--export", export, "--k1", k1, "--label", "v1", "--endpoint", "https://x.openai.azure.com/", "--deployment", "d", "--out", set, "--fixture-out", fixture, "--reported-lost", _reported.ToString(), "--reported-found", "P1F"],
            Embedder().Object,
            output,
            error,
            Ct);

        code.ShouldBe(ExperimentProgram.Ok, error.ToString());
        var parsed = LabelledSet.Load(set);
        parsed.Listings.Count.ShouldBe(3);
        parsed.Listings[0].Vector.Length.ShouldBe(3);
        parsed.Reported.ShouldNotBeNull();
        var json = await File.ReadAllTextAsync(fixture, Ct);
        json.ShouldNotContain("1111");
        json.ShouldNotContain("vector", Case.Insensitive);
        json.ShouldNotContain("\r");
        var data = K1Data.FromFixtureJson(json);
        data.Variant.ShouldBe("v1");
        data.Pairs.Count.ShouldBe(1);
        data.Pairs[0].IsTrue.ShouldBeTrue();
        data.Reported.ShouldNotBeNull();
        using var document = JsonDocument.Parse(json);
        document.RootElement.TryGetProperty("pairs", out _).ShouldBeTrue();
    }

    [Theory]
    [Trait("AC", "FEAT-032/NFR-Reproducibility")]
    [InlineData("--bogus")]
    [InlineData("--export", "a.json")]
    [InlineData("--export", "a.json", "--k1", "b.json", "--label", "v1")]
    [InlineData("--export", "a.json", "--k1", "b.json", "--label", "v1", "--dry-run", "--reported-lost", "not-a-guid")]
    public async Task Program_BadArguments_AreRefusedWithOneLine_AndNoStackTrace(params string[] args)
    {
        var error = new StringWriter();

        var code = await ExperimentProgram.RunAsync(args, null, new StringWriter(), error, Ct);

        code.ShouldBe(ExperimentProgram.BadInput);
        error.ToString().ShouldStartWith("Error:");
        error.ToString().ShouldNotContain("   at ");
    }

    [Fact]
    [Trait("AC", "FEAT-032/NFR-Reproducibility")]
    public async Task Program_AnInvalidEndpoint_IsRefusedBeforeAnyCall()
    {
        var export = Path.Combine(_directory.FullName, "export.json");
        var k1 = Path.Combine(_directory.FullName, "listings.json");
        await File.WriteAllTextAsync(export, Export(), Ct);
        await File.WriteAllTextAsync(k1, K1Listings, Ct);
        var error = new StringWriter();

        var code = await ExperimentProgram.RunAsync(
            ["--export", export, "--k1", k1, "--label", "v1", "--endpoint", "https://evil.example.com/", "--deployment", "d", "--out", Path.Combine(_directory.FullName, "s.json"), "--reported-lost", _reported.ToString(), "--reported-found", "P1F"],
            null,
            new StringWriter(),
            error,
            Ct);

        code.ShouldBe(ExperimentProgram.BadInput);
        error.ToString().ShouldContain("endpoint");
    }
}
