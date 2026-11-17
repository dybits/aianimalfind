using Main.Application.Abstractions;
using Main.Application.Listings.ChipMatching;
using Main.Application.Observability;
using Main.Application.Results;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Main.Application.Listings.Matches;

/// <summary>
/// <c>GET /api/listings/{id}/chip-matches</c> (FEAT-017 US-2, US-4, US-5): the chip matches of the caller's own Active listing for the redirect
/// page, newest counterpart first. A listing that is unknown, deleted or someone else's answers the one 404; an own Closed or Removed one
/// answers 409. The matches are marked as seen only after a successful read. The chip number is read inside the query and never leaves it.
/// </summary>
public sealed class GetChipMatchesHandler(
    IListingQueries queries,
    IChipMatchQueries chipQueries,
    IMatchSeen seen,
    IOptions<ChipMatchingOptions> options,
    TimeProvider time,
    MainMetrics metrics,
    ILogger<GetChipMatchesHandler> logger)
{
    public async Task<OperationResult<ChipMatchesView>> HandleAsync(Guid userId, Guid listingId, CancellationToken cancellationToken)
    {
        try
        {
            var (own, failure) = await MatchCards.OwnActiveListingAsync<ChipMatchesView>(queries, userId, listingId, cancellationToken);
            if (own is null)
            {
                return failure!;
            }

            var take = options.Value.RedirectTake;
            var found = await chipQueries.FindForListingAsync(listingId, take, cancellationToken);
            var more = found.HasMore ? await chipQueries.CountMoreAsync(listingId, take, cancellationToken) : 0;
            await seen.MarkSeenAsync(listingId, time.GetUtcNow(), cancellationToken);

            metrics.MatchesRequest("chip");
            return OperationResult<ChipMatchesView>.Ok(new ChipMatchesView([.. found.Items.Select(row => MatchCards.ChipCard(row, own))], more));
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            MainLog.DataAccessFailed(logger, exception.GetType().Name);
            return OperationResult<ChipMatchesView>.Unavailable(ResultCodes.DatabaseUnavailable);
        }
    }
}
