using Main.Application.Abstractions;
using Main.Application.ContactRequests;
using Main.Application.Listings.ChipMatching;
using Main.Application.Observability;
using Main.Application.Results;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Main.Application.Listings.Matches;

/// <summary>
/// <c>GET /api/listings/{id}/matches</c> (FEAT-017 US-9, US-10): the chip matches first, then the analysis state from the result document of the
/// AI service. A document that cannot be read is not an error: the state is <c>Unavailable</c> and the chip entries are still returned. The vector
/// entries follow the tier the caller asks for (0 = the strongest group; each higher tier adds the next weaker group, FEAT-022). The owner and Active
/// check comes first, so a foreign listing answers the same 404 for every tier.
/// </summary>
public sealed class GetListingMatchesHandler(
    IListingQueries queries,
    IChipMatchQueries chipQueries,
    IAiResultsReader results,
    IMatchSeen seen,
    IMatchDismissals dismissals,
    IMatchConfirmations confirmations,
    IContactRequestQueries contactQueries,
    IOptions<ContactRequestsOptions> contactOptions,
    IOptions<ChipMatchingOptions> options,
    IOptions<MatchDisplayOptions> display,
    TimeProvider time,
    MainMetrics metrics,
    ILogger<GetListingMatchesHandler> logger)
{
    public async Task<OperationResult<ListingMatchesView>> HandleAsync(Guid userId, Guid listingId, int tier, CancellationToken cancellationToken)
    {
        try
        {
            var (own, failure) = await MatchCards.OwnActiveListingAsync<ListingMatchesView>(queries, userId, listingId, cancellationToken);
            if (own is null)
            {
                return failure!;
            }

            var take = options.Value.RedirectTake;
            var found = await chipQueries.FindForListingAsync(listingId, take, cancellationToken);
            var more = found.HasMore ? await chipQueries.CountMoreAsync(listingId, take, cancellationToken) : 0;

            // No photo: the AI side has nothing to analyse, so its document is not read at all (FEAT-031).
            var hasPhotos = own.Photos.Count > 0;
            var read = hasPhotos
                ? await results.ReadMatchesAsync(listingId, cancellationToken)
                : AiResultsRead.NotFound;

            var state = MatchStateMapper.Map(
                read.Document?.AnalysisState,
                hasLiveChipMatch: found.Items.Count > 0,
                documentReadable: read.Status != AiResultsStatus.Unreadable,
                hasPhotos: hasPhotos);

            await seen.MarkSeenAsync(listingId, time.GetUtcNow(), cancellationToken);

            var page = await VectorMatches.BuildAsync(read.Status == AiResultsStatus.Read ? read.Document : null, own, listingId, chipQueries, dismissals, found.Items, tier, display.Value, cancellationToken);

            // The removed matches (FEAT-035): the chip ones first, then the AI ones by score; a counterpart that is both is listed once, as chip. Capped in total. They get no
            // contact state (nothing can be confirmed from the collapsed list) and do not count in any other number.
            var dismissedChip = await chipQueries.FindDismissedForListingAsync(listingId, display.Value.MaxItems, cancellationToken);
            var dismissedChipIds = dismissedChip.Select(row => row.Id).ToHashSet();
            var dismissedItems = dismissedChip.Select(row => MatchCards.ChipCard(row, own))
                .Concat((page.Dismissed ?? []).Where(card => !dismissedChipIds.Contains(card.ListingId)))
                .Take(display.Value.MaxItems)
                .ToList();

            // The contact state of every shown card (FEAT-029): the same rule as the confirm endpoint; nothing is written here.
            var chipCards = found.Items.Select(row => MatchCards.ChipCard(row, own)).ToList();
            var shownIds = chipCards.Concat(page.Items).Select(card => card.ListingId).Distinct().ToList();
            var withContact = await MatchCards.WithContactAsync([.. chipCards, .. page.Items], userId, listingId, shownIds, confirmations, contactQueries, time, contactOptions.Value, cancellationToken);

            metrics.MatchesRequest("matches");
            return OperationResult<ListingMatchesView>.Ok(new ListingMatchesView(
                state,
                read.Status == AiResultsStatus.Read ? read.Document?.Notice : null,
                [.. withContact.Take(chipCards.Count)],
                more,
                [.. withContact.Skip(chipCards.Count)],
                page.ShownTier,
                page.HiddenCount,
                page.NextTier,
                dismissedItems));
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            MainLog.DataAccessFailed(logger, exception.GetType().Name);
            return OperationResult<ListingMatchesView>.Unavailable(ResultCodes.DatabaseUnavailable);
        }
    }
}
