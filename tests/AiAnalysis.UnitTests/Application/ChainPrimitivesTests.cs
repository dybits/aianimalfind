using System.Text.Json;
using AiAnalysis.Application;
using AiAnalysis.Application.Chain;
using AiAnalysis.Domain;

namespace AiAnalysis.UnitTests.Application;

/// <summary>The pure helpers of the chain: keys, embedding text, cached step JSON, the daily schedule.</summary>
public sealed class ChainPrimitivesTests
{
    private static readonly Guid _a = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001");
    private static readonly Guid _b = Guid.Parse("bbbbbbbb-0000-0000-0000-000000000002");

    [Fact]
    [Trait("AC", "FEAT-007/US-4/S2")]
    public void ChainKey_SameInputs_SameKey_AndThirtyTwoBytes()
    {
        var key = ChainKey.Compute([_a, _b], "p1", "m1");

        key.Length.ShouldBe(32);
        key.ShouldBe(ChainKey.Compute([_a, _b], "p1", "m1"));
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-4/S2")]
    public void ChainKey_DiffersByPrecedingPhotosOrderPromptAndModel()
    {
        var baseKey = ChainKey.Compute([_a, _b], "p1", "m1");

        ChainKey.Compute([_b, _a], "p1", "m1").ShouldNotBe(baseKey);
        ChainKey.Compute([_a], "p1", "m1").ShouldNotBe(baseKey);
        ChainKey.Compute([], "p1", "m1").ShouldNotBe(baseKey);
        ChainKey.Compute([_a, _b], "p2", "m1").ShouldNotBe(baseKey);
        ChainKey.Compute([_a, _b], "p1", "m2").ShouldNotBe(baseKey);
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-4/S2")]
    public void ChainKey_RejectsBlankVersions()
    {
        Should.Throw<ArgumentException>(() => ChainKey.Compute([], " ", "m"));
        Should.Throw<ArgumentException>(() => ChainKey.Compute([], "p", ""));
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-1/S1")]
    public void EmbeddingText_UsesTheCanonicalLayoutAndLeavesOutAlternatives()
    {
        var merged = new MergedTraits(
            new TraitValue<SpeciesKind>(SpeciesKind.Cat, 0.9),
            new TraitValue<string>("tabby", 0.7),
            [new ColourTrait("grey", 0.9), new ColourTrait("white", 0.8), new ColourTrait("orange", 0.6, IsAlternative: true)],
            new TraitValue<AnimalSize>(AnimalSize.Small, 0.8),
            new TraitValue<string>("white paws", 0.8),
            new TraitValue<CollarState>(CollarState.Yes, 0.9),
            "red collar",
            "A grey tabby cat.",
            [],
            0);

        EmbeddingText.Build(merged).ShouldBe("cat. Breed guess: tabby. Colours: grey, white. Size: small. Collar: yes red collar. Markings: white paws. A grey tabby cat.");
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-1/S1")]
    public void EmbeddingText_UnknownTraits_AreSpelledOutAndLayoutIsOneLine()
    {
        var merged = MergedTraits.Empty with { Description = "Line one.\nLine two.\t  End." };

        var text = EmbeddingText.Build(merged);

        text.ShouldBe("animal. Breed guess: unknown. Colours: unknown. Size: unknown. Collar: unknown. Markings: none. Line one. Line two. End.");
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-4/S1")]
    public void EmbeddingText_SameTraits_SameHash_AChangeChangesIt()
    {
        var one = MergedTraits.Empty with { Description = "A dog." };
        var other = MergedTraits.Empty with { Description = "A cat." };

        EmbeddingText.Hash(EmbeddingText.Build(one)).ShouldBe(EmbeddingText.Hash(EmbeddingText.Build(one)));
        EmbeddingText.Hash(EmbeddingText.Build(one)).ShouldNotBe(EmbeddingText.Hash(EmbeddingText.Build(other)));
        EmbeddingText.Hash("x").Length.ShouldBe(32);
    }

    [Fact]
    public void StepOutputJson_RoundTrips_AndReadsEnumsAsNames()
    {
        var output = new StepOutput(
            StepOutcome.Animal,
            SameAnimalVerdict.Same,
            0.8,
            new TraitSet(new TraitValue<SpeciesKind>(SpeciesKind.Dog, 0.9), null, [new TraitValue<string>("black", 0.9)], new TraitValue<AnimalSize>(AnimalSize.Large, 0.7), null, null, null, "A dog."));

        var json = StepOutputJson.Serialize(output);

        json.ShouldContain("\"Animal\"");
        json.ShouldContain("\"Large\"");
        json.Length.ShouldBeLessThan(StepOutputJson.MaxLength);
        var back = StepOutputJson.TryDeserialize(json).ShouldNotBeNull();
        back.Outcome.ShouldBe(StepOutcome.Animal);
        back.Traits.Colours.Single().Value.ShouldBe("black");
        back.Traits.Size!.Value.ShouldBe(AnimalSize.Large);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("{\"outcome\":\"Banana\"}")]
    public void StepOutputJson_Garbage_IsNull(string json)
    {
        StepOutputJson.TryDeserialize(json).ShouldBeNull();
    }

    [Fact]
    public void StepOutput_DifferentAnimalRules()
    {
        StepOutput.Nothing(StepOutcome.NotAnimal).IsIncluded.ShouldBeFalse();
        new StepOutput(StepOutcome.Animal, SameAnimalVerdict.DifferentSpecies, 0.1, TraitSet.Empty).IsDifferentAnimal.ShouldBeTrue();
        new StepOutput(StepOutcome.Animal, SameAnimalVerdict.DifferentIndividual, 0.7, TraitSet.Empty).IsDifferentAnimal.ShouldBeTrue();
        new StepOutput(StepOutcome.Animal, SameAnimalVerdict.DifferentIndividual, 0.69, TraitSet.Empty).IsIncluded.ShouldBeTrue();
        new StepOutput(StepOutcome.Animal, SameAnimalVerdict.Unsure, 0.99, TraitSet.Empty).IsIncluded.ShouldBeTrue();
    }

    [Theory]
    [InlineData("2026-10-20T10:00:00Z", "2026-10-21T00:15:00Z")]
    [InlineData("2026-10-20T00:14:59Z", "2026-10-20T00:15:00Z")]
    [InlineData("2026-10-20T00:15:00Z", "2026-10-21T00:15:00Z")]
    [InlineData("2026-12-31T23:59:00Z", "2027-01-01T00:15:00Z")]
    public void DailySchedule_NextRun_IsTheNextQuarterPastMidnightUtc(string now, string expected)
    {
        DailySchedule.NextRun(DateTimeOffset.Parse(now, null, System.Globalization.DateTimeStyles.AssumeUniversal))
            .ShouldBe(DateTimeOffset.Parse(expected, null, System.Globalization.DateTimeStyles.AssumeUniversal));
    }

    [Fact]
    public void DailySchedule_DayOf_IsTheUtcDay()
    {
        DailySchedule.DayOf(new DateTimeOffset(2026, 10, 20, 1, 0, 0, TimeSpan.FromHours(3))).ShouldBe(new DateOnly(2026, 10, 19));
    }

    [Fact]
    public void StepOutputJson_IsPlainJson()
    {
        using var document = JsonDocument.Parse(StepOutputJson.Serialize(StepOutput.Nothing(StepOutcome.Unusable)));
        document.RootElement.GetProperty("outcome").GetString().ShouldBe("Unusable");
    }
}
