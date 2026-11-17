using Main.Application.Abstractions;
using Main.Application.Observability;
using Main.Application.Results;
using Microsoft.Extensions.Logging;

namespace Main.Application.Listings.Matches;

/// <summary>
/// <c>DELETE /api/listings/{id}/matches/{counterpartId}/dismissal</c> (FEAT-017 US-9, Undo): puts a dismissed counterpart back on the author's list.
/// Idempotent, also when nothing was dismissed. Sends no signal: the undo is a gain (the next document of the listing carries the hold).
/// Works for the caller's own listing in any status except deleted.
/// </summary>
public sealed class UndoDismissalHandler(
    IListingQueries queries,
    IMatchDismissals dismissals,
    MainMetrics metrics,
    ILogger<UndoDismissalHandler> logger)
{
    public async Task<OperationResult<bool>> HandleAsync(Guid userId, Guid listingId, Guid counterpartId, CancellationToken cancellationToken)
    {
        try
        {
            var row = await queries.GetPublicAsync(listingId, cancellationToken);
            if (row is null || row.IsDeleted || row.AuthorId != userId)
            {
                return OperationResult<bool>.NotFound(ResultCodes.ListingNotFound);
            }

            await dismissals.RemoveAsync(listingId, counterpartId, cancellationToken);
            metrics.MatchDismissal("undo");
            return OperationResult<bool>.Ok(true);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            MainLog.DataAccessFailed(logger, exception.GetType().Name);
            return OperationResult<bool>.Unavailable(ResultCodes.DatabaseUnavailable);
        }
    }
}
