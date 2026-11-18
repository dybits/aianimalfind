using Main.Application.Abstractions;
using Main.Application.Listings.ChipMatching;

namespace Main.Application.Listings.Matches;

/// <summary>
/// Turns the matches of the AI result document into cards (FEAT-017 US-9, US-10): entries with a code or a band outside the contract are dropped, a
/// counterpart that is a live chip match is shown once (as the chip entry), a dismissed one is hidden, and only counterparts that Main says are
/// Active and not deleted survive (so a document older than a close or delete cannot show a gone listing). The cards hold public fields only:
/// no chip number, no exact point, no author id. At most ten, best score first.
/// </summary>
internal static class VectorMatches
{
    /// <summary>The most AI suggestions in a response.</summary>
    public const int MaxItems = 10;

    public static async Task<IReadOnlyList<MatchCardView>> BuildAsync(
        AiMatchesDocument? document,
        PublicListingRow own,
        Guid listingId,
        IChipMatchQueries chipQueries,
        IMatchDismissals? dismissals,
        IReadOnlyList<ChipCounterpartRow> shownChipItems,
        CancellationToken cancellationToken)
    {
        if (document is null || document.Matches.Count == 0)
        {
            return [];
        }

        var entries = document.Matches
            .Where(IsValid)
            .Where(match => match.CounterpartListingId != listingId)
            .DistinctBy(match => match.CounterpartListingId)
            .OrderByDescending(match => match.Score)
            .Take(20)
            .ToList();
        if (entries.Count == 0)
        {
            return [];
        }

        var ids = entries.Select(match => match.CounterpartListingId).ToList();
        var dismissed = dismissals is null ? new HashSet<Guid>() : await dismissals.GetDismissedAsync(listingId, ids, cancellationToken);
        var chip = await chipQueries.FilterLiveChipMatchesAsync(listingId, ids, cancellationToken);
        var shown = shownChipItems.Select(row => row.Id).ToHashSet();

        var wanted = ids.Where(id => !dismissed.Contains(id) && !chip.Contains(id) && !shown.Contains(id)).ToList();
        if (wanted.Count == 0)
        {
            return [];
        }

        var cards = (await chipQueries.GetCounterpartCardsAsync(wanted, own.Type, own.AuthorId, cancellationToken)).ToDictionary(row => row.Id);
        var result = new List<MatchCardView>();
        foreach (var entry in entries)
        {
            if (!cards.TryGetValue(entry.CounterpartListingId, out var card))
            {
                continue;
            }

            result.Add(new MatchCardView(
                card.Id,
                MatchKind.Vector,
                card.Title,
                card.Type,
                card.Species,
                card.OccurredOn,
                card.AreaText,
                card.FirstPhotoId,
                (int)Math.Round(entry.Score * 100, MidpointRounding.AwayFromZero),
                entry.DistanceBand,
                Math.Abs(entry.DaysApart),
                [.. entry.Reasons]));
            if (result.Count == MaxItems)
            {
                break;
            }
        }

        return result;
    }

    private static bool IsValid(AiMatchItem match) =>
        match.Score is >= 0 and <= 1
        && DistanceBands.All.Contains(match.DistanceBand)
        && match.Reasons is not null
        && match.Reasons.All(MatchReasons.All.Contains);
}
