using AiAnalysis.Application.Chain;
using AiAnalysis.Domain;

namespace AiAnalysis.UnitTests.Application;

/// <summary>The merge rules BR-10 to BR-12 (pure): fill, extend, conflicts, alternatives, limits.</summary>
public sealed class TraitMergerTests
{
    private static TraitSet Traits(
        SpeciesKind? species = null,
        string? breed = null,
        double breedConfidence = 0.8,
        string[]? colours = null,
        AnimalSize? size = null,
        double sizeConfidence = 0.8,
        string? markings = null,
        CollarState? collar = null,
        string? collarDescription = null,
        double collarConfidence = 0.8,
        string? description = null,
        double confidence = 0.8) => new(
        species is null ? null : new TraitValue<SpeciesKind>(species.Value, confidence),
        breed is null ? null : new TraitValue<string>(breed, breedConfidence),
        [.. (colours ?? []).Select(colour => new TraitValue<string>(colour, confidence))],
        size is null ? null : new TraitValue<AnimalSize>(size.Value, sizeConfidence),
        markings is null ? null : new TraitValue<string>(markings, confidence),
        collar is null ? null : new TraitValue<CollarState>(collar.Value, collarConfidence),
        collarDescription,
        description);

    [Fact]
    [Trait("AC", "FEAT-007/US-1/S1")]
    public void Merge_FirstPhoto_GivesTheBaseTraits()
    {
        var merged = TraitMerger.Merge([Traits(SpeciesKind.Dog, "labrador", colours: ["black"], size: AnimalSize.Large, description: "A black dog.")]);

        merged.Species!.Value.ShouldBe(SpeciesKind.Dog);
        merged.BreedGuess!.Value.ShouldBe("labrador");
        merged.Colours.Select(colour => colour.Value).ShouldBe(["black"]);
        merged.Size!.Value.ShouldBe(AnimalSize.Large);
        merged.Description.ShouldBe("A black dog.");
        merged.Conflicts.ShouldBe(0);
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-1/S1")]
    public void Merge_AdditionsFillUnknownTraitsAndExtendColoursAndMarkings()
    {
        var merged = TraitMerger.Merge(
        [
            Traits(SpeciesKind.Dog, colours: ["black"], markings: "white chest"),
            Traits(breed: "labrador", colours: ["white"], size: AnimalSize.Medium, markings: "short tail", collar: CollarState.Yes, collarDescription: "red collar"),
        ]);

        merged.BreedGuess!.Value.ShouldBe("labrador");
        merged.Size!.Value.ShouldBe(AnimalSize.Medium);
        merged.Colours.Select(colour => colour.Value).ShouldBe(["black", "white"]);
        merged.Markings!.Value.ShouldBe("white chest; short tail");
        merged.Collar!.Value.ShouldBe(CollarState.Yes);
        merged.CollarDescription.ShouldBe("red collar");
        merged.Conflicts.ShouldBe(0);
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-1/S1")]
    public void Merge_ConflictHigherConfidenceWins_LoserAtOrAboveHalfIsKeptAsAnAlternative()
    {
        var merged = TraitMerger.Merge([Traits(breed: "beagle", breedConfidence: 0.6), Traits(breed: "foxhound", breedConfidence: 0.9)]);

        merged.BreedGuess!.Value.ShouldBe("foxhound");
        merged.Alternatives.ShouldHaveSingleItem().ShouldBe(new TraitAlternative("breed", "beagle", 0.6));
        merged.Conflicts.ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-1/S1")]
    public void Merge_ConflictTie_KeepsTheEarlierPhoto()
    {
        var merged = TraitMerger.Merge([Traits(size: AnimalSize.Small, sizeConfidence: 0.7), Traits(size: AnimalSize.Large, sizeConfidence: 0.7)]);

        merged.Size!.Value.ShouldBe(AnimalSize.Small);
        merged.Alternatives.ShouldHaveSingleItem().Value.ShouldBe("Large");
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-1/S1")]
    public void Merge_LoserBelowHalf_IsNotKept()
    {
        var merged = TraitMerger.Merge([Traits(breed: "beagle", breedConfidence: 0.9), Traits(breed: "foxhound", breedConfidence: 0.49)]);

        merged.BreedGuess!.Value.ShouldBe("beagle");
        merged.Alternatives.ShouldBeEmpty();
        merged.Conflicts.ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-1/S1")]
    public void Merge_SameValueAgain_RaisesTheConfidenceWithoutAConflict()
    {
        var merged = TraitMerger.Merge([Traits(breed: "Beagle", breedConfidence: 0.5), Traits(breed: "beagle", breedConfidence: 0.9)]);

        merged.BreedGuess!.Confidence.ShouldBe(0.9);
        merged.Conflicts.ShouldBe(0);
        merged.Alternatives.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-1/S1")]
    public void Merge_Colours_AreDeduplicatedIgnoringCaseAndLimitedToFive()
    {
        var merged = TraitMerger.Merge(
        [
            Traits(colours: ["black", "white", "brown"]),
            Traits(colours: ["BLACK", "grey", "tan", "ginger", "cream"]),
        ]);

        merged.PrimaryColours.Select(colour => colour.Value).ShouldBe(["black", "white", "brown", "grey", "tan"]);
        merged.Colours.Where(colour => colour.IsAlternative).Select(colour => colour.Value).ShouldBe(["ginger", "cream"]);
        merged.Conflicts.ShouldBe(2);
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-1/S1")]
    public void Merge_ColourBeyondTheFiveAndBelowHalf_IsDropped()
    {
        var first = Traits(colours: ["a", "b", "c", "d", "e"]);
        var weak = new TraitSet(null, null, [new TraitValue<string>("f", 0.3)], null, null, null, null, null);

        var merged = TraitMerger.Merge([first, weak]);

        merged.Colours.Count.ShouldBe(5);
        merged.Colours.ShouldAllBe(colour => !colour.IsAlternative);
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-1/S1")]
    public void Merge_MarkingsAreClippedTo200Characters_AndNotRepeated()
    {
        var long1 = new string('a', 150);
        var long2 = new string('b', 150);

        var merged = TraitMerger.Merge([Traits(markings: long1), Traits(markings: long2), Traits(markings: long1.ToUpperInvariant())]);

        merged.Markings!.Value.Length.ShouldBeLessThanOrEqualTo(200);
        merged.Markings.Value.ShouldStartWith(long1);
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-1/S1")]
    public void Merge_Description_IsTheLastAcceptedOneAndClippedTo400()
    {
        var merged = TraitMerger.Merge([Traits(description: "First."), Traits(), Traits(description: new string('x', 500))]);

        merged.Description.Length.ShouldBe(400);
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-1/S1")]
    public void Merge_ConfidencesAreClamped()
    {
        var merged = TraitMerger.Merge([new TraitSet(new TraitValue<SpeciesKind>(SpeciesKind.Cat, 7), null, [new TraitValue<string>("grey", -3)], null, null, null, null, null)]);

        merged.Species!.Confidence.ShouldBe(1);
        merged.Colours.Single().Confidence.ShouldBe(0);
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-1/S1")]
    public void Merge_CollarNotWorn_HasNoDescription()
    {
        var merged = TraitMerger.Merge([Traits(collar: CollarState.No, collarDescription: "blue collar")]);

        merged.Collar!.Value.ShouldBe(CollarState.No);
        merged.CollarDescription.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-1/S1")]
    public void Merge_NothingToMerge_IsEmpty()
    {
        TraitMerger.Merge([]).ShouldBe(MergedTraits.Empty);
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-1/S1")]
    public void Merge_IsDeterministic()
    {
        var inputs = new[] { Traits(SpeciesKind.Dog, "beagle", colours: ["tan", "white"], markings: "spot"), Traits(breed: "foxhound", breedConfidence: 0.95, colours: ["black"]) };

        var first = TraitMerger.Merge(inputs);
        var second = TraitMerger.Merge(inputs);

        EmbeddingText.Build(first).ShouldBe(EmbeddingText.Build(second));
        first.Colours.ShouldBe(second.Colours);
        first.Alternatives.ShouldBe(second.Alternatives);
        first.Conflicts.ShouldBe(second.Conflicts);
    }
}
