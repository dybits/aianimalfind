using Main.Application.Abstractions;
using Main.Application.Listings.ChipMatching;
using Main.Application.Observability;
using Main.Application.Results;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Main.Application.Listings.Matches;

/// <summary>
/// <c>GET /api/listings/{id}/matches</c> (FEAT-017 US-9, US-10): the chip matches first, then the analysis state from the result document of the
/// AI service. A document that cannot be read is not an error: the state is <c>Unavailable</c> and the chip entries are still returned. The vector
/// entries arrive with the vector part of the feature (the list is empty until then).
/// </summary>
public sealed class GetListingMatchesHandler(
    IListingQueries queries,
    IChipMatchQueries chipQueries,
    IAiResultsReader results,
    IMatchSeen seen,
    IMatchDismissals dismissals,
    IOptions<ChipMatchingOptions> options,
    TimeProvider time,
    MainMetrics metrics,
    ILogger<GetListingMatchesHandler> logger)
{
    public async Task<OperationResult<ListingMatchesView>> HandleAsync(Guid userId, Guid listingId, CancellationToken cancellationToken)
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

            var read = await results.ReadMatchesAsync(listingId, cancellationToken);

            var state = MatchStateMapper.Map(
                read.Document?.AnalysisState,
                hasLiveChipMatch: found.Items.Count > 0,
                documentReadable: read.Status != AiResultsStatus.Unreadable);

            await seen.MarkSeenAsync(listingId, time.GetUtcNow(), cancellationToken);

            metrics.MatchesRequest("matches");
            return OperationResult<ListingMatchesView>.Ok(new ListingMatchesView(
                state,
                read.Status == AiResultsStatus.Read ? read.Document?.Notice : null,
                [.. found.Items.Select(row => MatchCards.ChipCard(row, own))],
                more,
                await VectorMatches.BuildAsync(read.Status == AiResultsStatus.Read ? read.Document : null, own, listingId, chipQueries, dismissals, found.Items, cancellationToken)));
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            MainLog.DataAccessFailed(logger, exception.GetType().Name);
            return OperationResult<ListingMatchesView>.Unavailable(ResultCodes.DatabaseUnavailable);
        }
    }
}
