using Main.Application.Abstractions;
using Main.Application.Listings.ChipMatching;

namespace Main.Application.Listings.Matches;

/// <summary>
/// Turns the matches of the AI result document into cards (FEAT-017 US-9, US-10, FEAT-022 US-5): entries with a code or a band outside the contract
/// are dropped, a counterpart that is a live chip match is shown once (as the chip entry), a dismissed one is hidden, and only counterparts that
/// Main says are Active and not deleted survive (so a document older than a close or delete cannot show a gone listing). What is left is sorted
/// best score first (ties by counterpart id, so the order is stable on every refresh), cut at the floor (the last tier border, on the exact score)
/// and split into tiers by the whole percentage that the card shows. The cards hold public fields only: no chip number, no exact point, no author id.
/// </summary>
internal static class VectorMatches
{
    /// <summary>
    /// The most entries of one result document that are used (S-1): the highest accepted <c>Matching:MaxStored</c>. AiAnalysis writes the
    /// document with its own identity, so this is defence in depth that keeps the counterpart lookup bounded.
    /// </summary>
    internal const int MaxDocumentEntries = 100;

    /// <summary>
    /// The tier of a displayed whole percentage: 0 from the first border up, 1 from the second up, and so on; -1 under the last border (never shown).
    /// </summary>
    public static int TierOf(int percent, IReadOnlyList<int> borders)
    {
        ArgumentNullException.ThrowIfNull(borders);

        for (var tier = 0; tier < borders.Count; tier++)
        {
            if (percent >= borders[tier])
            {
                return tier;
            }
        }

        return -1;
    }

    /// <summary>The percentage a card shows for an exact score (the rounding is the same as on the card).</summary>
    public static int PercentOf(double score) => (int)Math.Round(score * 100, MidpointRounding.AwayFromZero);

    /// <summary>
    /// Builds the page of suggestions. <paramref name="tier"/> is the highest tier to include (cumulative), or <see langword="null"/> for the staff
    /// view: every suggestion from the floor up.
    /// </summary>
    public static async Task<VectorMatchPage> BuildAsync(
        AiMatchesDocument? document,
        PublicListingRow own,
        Guid listingId,
        IChipMatchQueries chipQueries,
        IMatchDismissals? dismissals,
        IReadOnlyList<ChipCounterpartRow> shownChipItems,
        int? tier,
        MatchDisplayOptions display,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(display);

        var borders = display.Borders;
        var shownTier = tier ?? borders.Count - 1;
        if (document is null || document.Matches.Count == 0)
        {
            return VectorMatchPage.Empty(shownTier);
        }

        var floor = borders[^1] / 100d;
        var entries = document.Matches
            .Where(IsValid)
            .Where(match => match.CounterpartListingId != listingId)
            .Where(match => match.Score >= floor)
            .DistinctBy(match => match.CounterpartListingId)
            .OrderByDescending(match => match.Score)
            .ThenBy(match => match.CounterpartListingId)
            .Take(MaxDocumentEntries)
            .ToList();
        if (entries.Count == 0)
        {
            return VectorMatchPage.Empty(shownTier);
        }

        var ids = entries.Select(match => match.CounterpartListingId).ToList();
        var dismissed = dismissals is null ? new HashSet<Guid>() : await dismissals.GetDismissedAsync(listingId, ids, cancellationToken);
        var chip = await chipQueries.FilterLiveChipMatchesAsync(listingId, ids, cancellationToken);
        var shown = shownChipItems.Select(row => row.Id).ToHashSet();

        var wanted = ids.Where(id => !dismissed.Contains(id) && !chip.Contains(id) && !shown.Contains(id)).ToList();

        // The dismissed ones join the same lookup (FEAT-035): the same live filter (Active, not deleted, opposite type, another author) applies to them.
        var dismissedIds = ids.Where(id => dismissed.Contains(id)).ToList();
        if (wanted.Count == 0 && dismissedIds.Count == 0)
        {
            return VectorMatchPage.Empty(shownTier);
        }

        var cards = (await chipQueries.GetCounterpartCardsAsync([.. wanted, .. dismissedIds], own.Type, own.AuthorId, cancellationToken)).ToDictionary(row => row.Id);
        var dismissedCards = new List<MatchCardView>();
        var visible = new List<MatchCardView>();
        var hiddenTiers = new List<int>();
        foreach (var entry in entries)
        {
            if (!cards.TryGetValue(entry.CounterpartListingId, out var card))
            {
                continue;
            }

            var percent = PercentOf(entry.Score);
            if (dismissed.Contains(entry.CounterpartListingId))
            {
                // Entries are already cut at the floor, so every dismissed one that is still live is listed, whatever tier was asked for.
                dismissedCards.Add(ToCard(card, entry, percent));
                continue;
            }

            var entryTier = TierOf(percent, borders);
            if (entryTier < 0)
            {
                continue;
            }

            if (entryTier > shownTier)
            {
                hiddenTiers.Add(entryTier);
                continue;
            }

            if (visible.Count < display.MaxItems)
            {
                visible.Add(ToCard(card, entry, percent));
            }
        }

        return new VectorMatchPage(visible, shownTier, hiddenTiers.Count, hiddenTiers.Count == 0 ? null : hiddenTiers.Min(), dismissedCards);
    }

    private static MatchCardView ToCard(ChipCounterpartRow card, AiMatchItem entry, int percent) => new(
        card.Id,
        MatchKind.Vector,
        card.Title,
        card.Type,
        card.Species,
        card.OccurredOn,
        card.AreaText,
        card.FirstPhotoId,
        percent,
        entry.DistanceBand,
        Math.Abs(entry.DaysApart),
        [.. entry.Reasons]);

    private static bool IsValid(AiMatchItem match) =>
        match.Score is >= 0 and <= 1
        && DistanceBands.All.Contains(match.DistanceBand)
        && match.Reasons is not null
        && match.Reasons.All(MatchReasons.All.Contains);
}
