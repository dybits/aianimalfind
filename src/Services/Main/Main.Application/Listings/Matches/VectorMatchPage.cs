namespace Main.Application.Listings.Matches;

/// <summary>The vector suggestions of one response and where they stand in the tiers.</summary>
/// <param name="Items">The shown suggestions, best first.</param>
/// <param name="ShownTier">The highest tier included (the requested one; the last tier for staff).</param>
/// <param name="HiddenCount">How many valid suggestions are in a lower tier than shown (0 for staff).</param>
/// <param name="NextTier">The lowest tier above <see cref="ShownTier"/> that has a hidden suggestion; an empty tier is skipped; null when nothing is hidden.</param>
/// <param name="Dismissed">
/// The AI matches the author dismissed that are still live and at or above the display floor, whatever the tier asked for, best first (FEAT-035). Empty for the staff view and when
/// the dismissals are not asked for. They are not counted in <paramref name="HiddenCount"/> and never carry a contact state.
/// </param>
public sealed record VectorMatchPage(IReadOnlyList<MatchCardView> Items, int ShownTier, int HiddenCount, int? NextTier, IReadOnlyList<MatchCardView>? Dismissed = null)
{
    public static VectorMatchPage Empty(int shownTier) => new([], shownTier, 0, null);
}
