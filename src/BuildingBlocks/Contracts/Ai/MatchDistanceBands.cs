namespace AIAnimalFind.Contracts.Ai;

/// <summary>The four distance bands of a match entry (computed from the two public points, never from the exact ones).</summary>
public static class MatchDistanceBands
{
    /// <summary>Less than 1 km.</summary>
    public const string Under1Km = "Under1Km";

    /// <summary>1 km up to (not including) 5 km.</summary>
    public const string From1To5Km = "From1To5Km";

    /// <summary>5 km up to (not including) 20 km.</summary>
    public const string From5To20Km = "From5To20Km";

    /// <summary>20 km or more.</summary>
    public const string Over20Km = "Over20Km";

    /// <summary>Every defined band.</summary>
    public static readonly IReadOnlyList<string> All = [Under1Km, From1To5Km, From5To20Km, Over20Km];
}
