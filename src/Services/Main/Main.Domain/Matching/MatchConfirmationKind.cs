namespace Main.Domain.Matching;

/// <summary>What kind of match the author confirmed (FEAT-029). Stored as a tinyint; the values never change.</summary>
public enum MatchConfirmationKind : byte
{
    /// <summary>The counterpart was a live microchip match when the author confirmed.</summary>
    Chip = 1,

    /// <summary>The counterpart was an AI suggestion (it was in the listing's result document) when the author confirmed.</summary>
    Ai = 2,
}
