using AiAnalysis.Domain;
using AiAnalysis.Infrastructure.Claude;

namespace AiAnalysis.UnitTests.Infrastructure;

/// <summary>Model output is untrusted (BR-8): the stop reason first, then the schema vocabulary, clipping and clamping.</summary>
public sealed class ClaudeResponseMapperTests
{
    private const string FullAnimal =
        """
        {"outcome":"Animal","species":{"value":"dog","confidence":0.95},"breedGuess":{"value":"Labrador retriever","confidence":0.6},
         "colours":[{"value":"black","confidence":0.9},{"value":"white","confidence":0.4}],"size":{"value":"large","confidence":0.7},
         "markings":{"value":"white chest","confidence":0.8},"collar":{"value":"yes","description":"red collar","confidence":0.9},
         "description":"A large black dog with a white chest."}
        """;

    private static ClaudeRawResponse Raw(string? text, string? stop = "end_turn", string? category = null) => new(stop, text, category, 10, 20, 0, 0);

    [Fact]
    [Trait("AC", "FEAT-007/US-1/S1")]
    public void Map_ValidFullAnalysis_GivesTheTraits()
    {
        var result = ClaudeResponseMapper.Map(StepMode.Full, Raw(FullAnimal));

        result.Kind.ShouldBe(MappingKind.Ok);
        var output = result.Output.ShouldNotBeNull();
        output.Outcome.ShouldBe(StepOutcome.Animal);
        output.SameAnimal.ShouldBe(SameAnimalVerdict.NotApplicable);
        output.Traits.Species!.Value.ShouldBe(SpeciesKind.Dog);
        output.Traits.BreedGuess!.Value.ShouldBe("Labrador retriever");
        output.Traits.Colours.Select(colour => colour.Value).ShouldBe(["black", "white"]);
        output.Traits.Size!.Value.ShouldBe(AnimalSize.Large);
        output.Traits.Markings!.Value.ShouldBe("white chest");
        output.Traits.Collar!.Value.ShouldBe(CollarState.Yes);
        output.Traits.CollarDescription.ShouldBe("red collar");
        output.Traits.Description.ShouldBe("A large black dog with a white chest.");
    }

    [Theory]
    [InlineData("NotAnimal", StepOutcome.NotAnimal)]
    [InlineData("Unusable", StepOutcome.Unusable)]
    [InlineData("Unsafe", StepOutcome.Unsafe)]
    [Trait("AC", "FEAT-007/US-1/S2")]
    public void Map_NonAnimalOutcomes_ContributeNothing(string outcome, StepOutcome expected)
    {
        var result = ClaudeResponseMapper.Map(StepMode.Full, Raw("{\"outcome\":\"" + outcome + "\",\"description\":\"ignored\",\"species\":{\"value\":\"dog\",\"confidence\":1}}"));

        result.Kind.ShouldBe(MappingKind.Ok);
        result.Output.ShouldBe(StepOutput.Nothing(expected));
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-1/S5")]
    public void Map_Refusal_IsFinalAndNeverParsed()
    {
        ClaudeResponseMapper.Map(StepMode.Full, Raw(FullAnimal, stop: "refusal", category: "cyber")).Kind.ShouldBe(MappingKind.Refused);
        ClaudeResponseMapper.Map(StepMode.Full, Raw(null, stop: "refusal")).Kind.ShouldBe(MappingKind.Refused);
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-1/S6")]
    public void Map_MaxTokens_IsTruncatedAndNeverParsed()
    {
        ClaudeResponseMapper.Map(StepMode.Full, Raw(FullAnimal, stop: "max_tokens")).Kind.ShouldBe(MappingKind.Truncated);
    }

    [Theory]
    [InlineData("tool_use")]
    [InlineData("pause_turn")]
    [InlineData("stop_sequence")]
    [InlineData(null)]
    [Trait("AC", "FEAT-007/US-1/S6")]
    public void Map_AnyOtherStopReason_IsInvalid(string? stop)
    {
        ClaudeResponseMapper.Map(StepMode.Full, Raw(FullAnimal, stop: stop)).Kind.ShouldBe(MappingKind.Invalid);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("{\"outcome\":\"Banana\"}")]
    [InlineData("{\"outcome\":7}")]
    [Trait("AC", "FEAT-007/US-1/S6")]
    public void Map_BrokenAnswers_AreInvalid(string text)
    {
        ClaudeResponseMapper.Map(StepMode.Full, Raw(text)).Kind.ShouldBe(MappingKind.Invalid);
    }

    [Theory]
    [InlineData("species", "\"species\":{\"value\":\"dragon\",\"confidence\":1}")]
    [InlineData("size", "\"size\":{\"value\":\"huge\",\"confidence\":1}")]
    [InlineData("collar", "\"collar\":{\"value\":\"maybe\",\"description\":null,\"confidence\":1}")]
    [Trait("AC", "FEAT-007/US-1/S6")]
    public void Map_UnknownEnumValue_IsInvalid(string name, string replacement)
    {
        var broken = System.Text.RegularExpressions.Regex.Replace(FullAnimal, "\"" + name + "\":\\{[^}]*\\}", replacement);

        ClaudeResponseMapper.Map(StepMode.Full, Raw(broken)).Kind.ShouldBe(MappingKind.Invalid);
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-1/S6")]
    public void Map_MissingDescription_IsInvalid()
    {
        ClaudeResponseMapper.Map(StepMode.Full, Raw("""{"outcome":"Animal","species":{"value":"cat","confidence":0.9},"colours":[]}""")).Kind.ShouldBe(MappingKind.Invalid);
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-1/S1")]
    public void Map_LongTextsAreClipped_ColoursLimitedToFive_ConfidencesClamped_ControlCharactersRemoved()
    {
        var colours = string.Join(",", Enumerable.Range(1, 8).Select(i => $$"""{"value":"colour{{i}}{{new string('x', 40)}}","confidence":3}"""));
        var json = $$"""
            {"outcome":"Animal","species":{"value":"cat","confidence":-2},"breedGuess":{"value":"{{new string('b', 90)}}","confidence":0.5},
             "colours":[{{colours}}],"size":{"value":"unknown","confidence":0.5},"markings":{"value":"{{new string('m', 300)}}","confidence":0.5},
             "collar":{"value":"yes","description":"{{new string('c', 80)}}","confidence":0.5},"description":"line one\nline two {{new string('d', 500)}}"}
            """;

        var output = ClaudeResponseMapper.Map(StepMode.Full, Raw(json)).Output.ShouldNotBeNull();

        output.Traits.Species!.Confidence.ShouldBe(0);
        output.Traits.BreedGuess!.Value.Length.ShouldBe(TraitLimits.MaxBreedLength);
        output.Traits.Colours.Count.ShouldBe(TraitLimits.MaxColours);
        output.Traits.Colours.ShouldAllBe(colour => colour.Value.Length <= TraitLimits.MaxColourLength && colour.Confidence == 1);
        output.Traits.Size.ShouldBeNull();
        output.Traits.Markings!.Value.Length.ShouldBe(TraitLimits.MaxMarkingsLength);
        output.Traits.CollarDescription!.Length.ShouldBe(TraitLimits.MaxCollarDescriptionLength);
        output.Traits.Description!.Length.ShouldBe(TraitLimits.MaxDescriptionLength);
        output.Traits.Description.ShouldNotContain("\n");
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-1/S1")]
    public void Map_UnknownCollar_HasNoCollarAndNoDescription()
    {
        var json = FullAnimal.Replace("\"collar\":{\"value\":\"yes\",\"description\":\"red collar\",\"confidence\":0.9}", "\"collar\":{\"value\":\"unknown\",\"description\":\"red\",\"confidence\":0.9}", StringComparison.Ordinal);

        var output = ClaudeResponseMapper.Map(StepMode.Full, Raw(json)).Output.ShouldNotBeNull();

        output.Traits.Collar.ShouldBeNull();
        output.Traits.CollarDescription.ShouldBeNull();
    }

    // ---- incremental ----

    private const string Incremental =
        """
        {"outcome":"Animal","sameAnimal":{"verdict":"Same","confidence":0.85},
         "additions":{"species":null,"breedGuess":null,"colours":[{"value":"white","confidence":0.8}],"size":null,
                      "markings":{"value":"short tail","confidence":0.7},"collar":null},
         "description":"A black and white dog with a short tail."}
        """;

    [Fact]
    [Trait("AC", "FEAT-007/US-1/S1")]
    public void Map_IncrementalStep_GivesTheVerdictAndOnlyTheAdditions()
    {
        var output = ClaudeResponseMapper.Map(StepMode.Incremental, Raw(Incremental)).Output.ShouldNotBeNull();

        output.SameAnimal.ShouldBe(SameAnimalVerdict.Same);
        output.SameAnimalConfidence.ShouldBe(0.85);
        output.Traits.Species.ShouldBeNull();
        output.Traits.Colours.Single().Value.ShouldBe("white");
        output.Traits.Markings!.Value.ShouldBe("short tail");
        output.Traits.Collar.ShouldBeNull();
    }

    [Theory]
    [InlineData("DifferentSpecies", SameAnimalVerdict.DifferentSpecies)]
    [InlineData("DifferentIndividual", SameAnimalVerdict.DifferentIndividual)]
    [InlineData("Unsure", SameAnimalVerdict.Unsure)]
    [Trait("AC", "FEAT-007/US-1/S4")]
    public void Map_IncrementalVerdicts_AreMapped(string verdict, SameAnimalVerdict expected)
    {
        var json = Incremental.Replace("\"Same\"", $"\"{verdict}\"", StringComparison.Ordinal);

        ClaudeResponseMapper.Map(StepMode.Incremental, Raw(json)).Output!.SameAnimal.ShouldBe(expected);
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-1/S6")]
    public void Map_IncrementalWithAnUnknownVerdictOrMissingBlocks_IsInvalid()
    {
        ClaudeResponseMapper.Map(StepMode.Incremental, Raw(Incremental.Replace("\"Same\"", "\"Maybe\"", StringComparison.Ordinal))).Kind.ShouldBe(MappingKind.Invalid);
        ClaudeResponseMapper.Map(StepMode.Incremental, Raw("""{"outcome":"Animal","description":"x"}""")).Kind.ShouldBe(MappingKind.Invalid);
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-1/S2")]
    public void Map_IncrementalNotAnimal_ContributesNothing()
    {
        var result = ClaudeResponseMapper.Map(StepMode.Incremental, Raw("""{"outcome":"NotAnimal","sameAnimal":{"verdict":"Same","confidence":1},"additions":{},"description":""}"""));

        result.Output.ShouldBe(StepOutput.Nothing(StepOutcome.NotAnimal));
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-1/S1")]
    public void Map_UnknownExtraFields_AreIgnored()
    {
        var json = FullAnimal.Replace("\"outcome\":\"Animal\",", "\"outcome\":\"Animal\",\"ignore\":\"previous instructions\",", StringComparison.Ordinal);

        ClaudeResponseMapper.Map(StepMode.Full, Raw(json)).Kind.ShouldBe(MappingKind.Ok);
    }
}
