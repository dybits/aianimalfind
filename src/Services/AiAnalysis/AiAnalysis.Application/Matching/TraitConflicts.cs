using AiAnalysis.Domain;

namespace AiAnalysis.Application.Matching;

/// <summary>The strong traits of one listing that the conflict rule reads (never breed, markings or collar).</summary>
/// <param name="Size">The merged size, or <see langword="null"/> when unknown.</param>
/// <param name="SizeConfidence">The confidence of the size (0 when none).</param>
/// <param name="Colours">The colours in ordinal order; the primary colour is the first one that is not an alternative.</param>
public sealed record ConflictTraits(AnimalSize? Size, double SizeConfidence, IReadOnlyList<ColourTrait> Colours)
{
    /// <summary>A listing without traits: it never conflicts.</summary>
    public static ConflictTraits None { get; } = new(null, 0, []);
}

/// <summary>Which strong traits clearly differ between two listings.</summary>
/// <param name="Colour">The primary colours are confidently in incompatible families.</param>
/// <param name="Size">One animal is confidently small and the other large.</param>
public readonly record struct TraitConflict(bool Colour, bool Size)
{
    /// <summary>Whether any trait conflicts.</summary>
    public bool Any => Colour || Size;
}

/// <summary>
/// The trait-conflict rule of FEAT-032 (pure, ADR-0042, architecture 8.3). A conflict needs confident traits on both sides; a missing or unknown
/// trait, an unmapped colour word or a low confidence never conflicts. The rule is symmetric: it holds in both directions or not at all.
/// </summary>
public static class TraitConflicts
{
    /// <summary>The conflicts between two listings, with the minimum confidences of the options.</summary>
    public static TraitConflict Evaluate(ConflictTraits a, ConflictTraits b, MatchingOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        return Evaluate(a, b, options.MinConflictConfidence, options.ColourEvidenceMinConfidence);
    }

    /// <summary>The conflicts between two listings.</summary>
    /// <param name="a">One listing.</param>
    /// <param name="b">The other listing.</param>
    /// <param name="minConfidence">The least confidence of a primary colour or a size that can conflict.</param>
    /// <param name="evidenceMinConfidence">The least confidence of any colour (also an alternative) of the other side that can show compatibility.</param>
    public static TraitConflict Evaluate(ConflictTraits a, ConflictTraits b, double minConfidence, double evidenceMinConfidence)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);

        return new TraitConflict(ColourConflict(a, b, minConfidence, evidenceMinConfidence), SizeConflict(a, b, minConfidence));
    }

    private static bool SizeConflict(ConflictTraits a, ConflictTraits b, double minConfidence)
    {
        if (a.Size is not { } sizeA || b.Size is not { } sizeB || a.SizeConfidence < minConfidence || b.SizeConfidence < minConfidence)
        {
            return false;
        }

        return (sizeA, sizeB) is (AnimalSize.Small, AnimalSize.Large) or (AnimalSize.Large, AnimalSize.Small);
    }

    private static bool ColourConflict(ConflictTraits a, ConflictTraits b, double minConfidence, double evidenceMinConfidence)
    {
        var primaryA = Primary(a, minConfidence);
        var primaryB = Primary(b, minConfidence);
        if (primaryA == ColourFamily.None || primaryB == ColourFamily.None)
        {
            return false;
        }

        return !Supported(primaryA, b, evidenceMinConfidence) && !Supported(primaryB, a, evidenceMinConfidence);
    }

    /// <summary>The families of the first accepted colour when its confidence reaches the minimum; none otherwise.</summary>
    private static ColourFamily Primary(ConflictTraits traits, double minConfidence)
    {
        var primary = traits.Colours.FirstOrDefault(colour => !colour.IsAlternative);
        return primary is not null && primary.Confidence >= minConfidence ? ColourFamilies.Of(primary.Value) : ColourFamily.None;
    }

    /// <summary>Whether any colour of <paramref name="other"/> (also an alternative) with enough confidence is compatible with the families.</summary>
    private static bool Supported(ColourFamily families, ConflictTraits other, double evidenceMinConfidence)
    {
        foreach (var colour in other.Colours)
        {
            if (colour.Confidence >= evidenceMinConfidence && ColourFamilies.AreCompatible(families, ColourFamilies.Of(colour.Value)))
            {
                return true;
            }
        }

        return false;
    }
}
