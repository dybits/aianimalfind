namespace Main.Application.Listings.Matches;

/// <summary>The vector suggestions of one response and where they stand in the tiers.</summary>
/// <param name="Items">The shown suggestions, best first.</param>
/// <param name="ShownTier">The highest tier included (the requested one; the last tier for staff).</param>
/// <param name="HiddenCount">How many valid suggestions are in a lower tier than shown (0 for staff).</param>
/// <param name="NextTier">The lowest tier above <see cref="ShownTier"/> that has a hidden suggestion; an empty tier is skipped; null when nothing is hidden.</param>
public sealed record VectorMatchPage(IReadOnlyList<MatchCardView> Items, int ShownTier, int HiddenCount, int? NextTier)
{
    public static VectorMatchPage Empty(int shownTier) => new([], shownTier, 0, null);
}
