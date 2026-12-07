using AiAnalysis.Application.Chain;
using AiAnalysis.Domain;

namespace AiAnalysis.UnitTests.Application;

/// <summary>FEAT-032 T14: the label-free embedding text (version 2).</summary>
public sealed class EmbeddingTextV2Tests
{
    private static MergedTraits Traits(string? description = "A white dog.", CollarState? collar = CollarState.No, string? collarText = null, string? markings = "none") => new(
        new TraitValue<SpeciesKind>(SpeciesKind.Dog, 0.9),
        new TraitValue<string>("miniature bull terrier", 0.8),
        [new ColourTrait("white", 0.97), new ColourTrait("black", 0.6, true)],
        new TraitValue<AnimalSize>(AnimalSize.Small, 0.9),
        markings is null ? null : new TraitValue<string>(markings, 0.5),
        collar is null ? null : new TraitValue<CollarState>(collar.Value, 0.9),
        collarText,
        description ?? string.Empty,
        [],
        0);

    [Fact]
    [Trait("AC", "FEAT-032/arch-8.6")]
    public void Build_SpeciesFirst_NoLabels_AlternativesAndNoneOmitted()
    {
        EmbeddingText.Version.ShouldBe(2);
        EmbeddingText.Build(Traits()).ShouldBe("dog. miniature bull terrier. white. small. no collar. A white dog.");
        EmbeddingText.Build(Traits()).ShouldNotContain(":");
    }

    [Fact]
    [Trait("AC", "FEAT-032/arch-8.6")]
    public void Build_UnknownAndEmptyParts_AreOmitted_AndFactsAreAppendedWithoutALabel()
    {
        var empty = new MergedTraits(null, null, [], null, null, null, null, string.Empty, [], 0);

        EmbeddingText.Build(empty).ShouldBe("animal.");
        EmbeddingText.Build(Traits(collar: null, markings: "torn left ear", description: null), "found near the park").ShouldBe("dog. miniature bull terrier. white. small. torn left ear. found near the park.");
        EmbeddingText.Build(Traits(collar: CollarState.Yes, collarText: "red collar")).ShouldContain("small. red collar. A white dog");
        EmbeddingText.Build(Traits(collar: CollarState.Yes)).ShouldContain("small. collar. A white dog");
    }

    [Fact]
    [Trait("AC", "FEAT-032/arch-8.6")]
    public void Build_NormalisesWhitespace_AndSameTraitsGiveTheSameHash()
    {
        var text = EmbeddingText.Build(Traits(description: "Line one.\nLine   two."));

        text.ShouldContain("Line one. Line two.");
        text.ShouldNotContain("\n");
        EmbeddingText.Hash(text).ShouldBe(EmbeddingText.Hash(EmbeddingText.Build(Traits(description: "Line one.\nLine   two."))));
    }

    [Fact]
    [Trait("AC", "FEAT-032/arch-5.4")]
    public void EmbeddingId_IsComposedWithT2()
    {
        EmbeddingText.EmbeddingId("text-embedding-3-small").ShouldBe("text-embedding-3-small/t2");
    }
}
