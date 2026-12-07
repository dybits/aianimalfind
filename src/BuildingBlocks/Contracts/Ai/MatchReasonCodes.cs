namespace AIAnimalFind.Contracts.Ai;

/// <summary>The closed list of reason codes a match entry can carry (FEAT-017). The UI turns each code into text and ignores unknown ones.</summary>
public static class MatchReasonCodes
{
    /// <summary>Same microchip number (set by Main, chip entries only).</summary>
    public const string SameMicrochip = "SameMicrochip";

    /// <summary>Same species (always true for a vector candidate).</summary>
    public const string SameSpecies = "SameSpecies";

    /// <summary>The similarity component is at least 0.60.</summary>
    public const string SimilarAppearance = "SimilarAppearance";

    /// <summary>The similarity component is at least 0.80 (replaces <see cref="SimilarAppearance"/>).</summary>
    public const string VerySimilarAppearance = "VerySimilarAppearance";

    /// <summary>Less than 5 km apart.</summary>
    public const string Nearby = "Nearby";

    /// <summary>At most 3 days apart.</summary>
    public const string CloseInTime = "CloseInTime";

    /// <summary>The AI is confident both animals have clearly different primary colours (FEAT-032). Replaces the appearance reasons.</summary>
    public const string DifferentColour = "DifferentColour";

    /// <summary>The AI is confident one animal is small and the other large (FEAT-032). Replaces the appearance reasons.</summary>
    public const string DifferentSize = "DifferentSize";

    /// <summary>Every defined code.</summary>
    public static readonly IReadOnlyList<string> All =
    [
        SameMicrochip,
        SameSpecies,
        SimilarAppearance,
        VerySimilarAppearance,
        Nearby,
        CloseInTime,
        DifferentColour,
        DifferentSize,
    ];
}
