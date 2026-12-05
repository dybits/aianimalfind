using Main.Application.Abstractions;
using Main.Application.Listings.ChipMatching;
using Main.Application.Observability;
using Main.Application.Results;
using Microsoft.Extensions.Logging;

namespace Main.Application.Listings.Matches;

/// <summary>
/// <c>POST /api/listings/{id}/matches/{counterpartId}/dismissal</c> (FEAT-017 US-9): the author hides a counterpart from their own list. Only a
/// counterpart that is a live chip match of this listing can be dismissed (decision D5; the vector branch arrives with the vector part of the
/// feature); everything else, including a counterpart that is not the caller's to know about, answers the same 404 <c>match-not-found</c>.
/// Dismissing twice is a success. The dismissal and a refresh of the own listing (outbox row and signal bump, so a lifted hold resumes the
/// analysis) happen in one transaction. A pair the author already confirmed (FEAT-029, BR-8) cannot be dismissed: the check runs inside the transaction under the
/// same per-user lock the confirmation takes, so a parallel confirm and dismiss cannot both win (409 <c>match-confirmed</c>).
/// </summary>
public sealed class DismissMatchHandler(
    IListingQueries queries,
    IChipMatchQueries chipQueries,
    IMatchDismissals dismissals,
    IMatchConfirmations confirmations,
    IAiResultsReader results,
    ChipFanOut chipFanOut,
    IUnitOfWork unitOfWork,
    IListingStateSignal signal,
    TimeProvider time,
    MainMetrics metrics,
    ILogger<DismissMatchHandler> logger)
{
    public async Task<OperationResult<bool>> HandleAsync(Guid userId, Guid listingId, Guid counterpartId, CancellationToken cancellationToken)
    {
        try
        {
            var (own, failure) = await MatchCards.OwnActiveListingAsync<bool>(queries, userId, listingId, cancellationToken);
            if (own is null)
            {
                return failure!;
            }

            var already = await dismissals.GetDismissedAsync(listingId, [counterpartId], cancellationToken);
            if (already.Contains(counterpartId))
            {
                return OperationResult<bool>.Ok(true);
            }

            // Decision D5: a counterpart can be dismissed when it is a live chip match of this listing or is in the listing's current result document.
            var isChip = await chipQueries.IsLiveChipMatchAsync(listingId, counterpartId, cancellationToken);
            if (!isChip)
            {
                var read = await results.ReadMatchesAsync(listingId, cancellationToken);
                if (read.Status != AiResultsStatus.Read || read.Document is null || !read.Document.Matches.Any(match => match.CounterpartListingId == counterpartId))
                {
                    return OperationResult<bool>.NotFound(ResultCodes.MatchNotFound);
                }
            }

            var now = time.GetUtcNow();
            OperationResult<bool>? refused = null;
            await unitOfWork.RunAsync(
                async token =>
                {
                    // The operation may run again after a transient fault: start from nothing every time.
                    refused = null;

                    // The confirmation takes the same lock, so the check below sees every confirmation that committed before this dismissal.
                    if (!await unitOfWork.AcquireUserQuotaLockAsync(userId, token))
                    {
                        refused = OperationResult<bool>.Conflict(ResultCodes.TryAgain);
                        return false;
                    }

                    if (await confirmations.GetAsync(listingId, counterpartId, token) is not null)
                    {
                        refused = OperationResult<bool>.Conflict(ResultCodes.MatchConfirmed);
                        return false;
                    }

                    await dismissals.AddAsync(listingId, counterpartId, now, token);
                    if (isChip)
                    {
                        // The own listing may have to resume its analysis; a dismissed AI suggestion changes nothing for the AI side.
                        await chipFanOut.OnDismissedAsync(listingId, now, token);
                    }

                    await unitOfWork.SaveChangesAsync(token);
                    return true;
                },
                cancellationToken);

            if (refused is not null)
            {
                if (refused.Code == ResultCodes.MatchConfirmed)
                {
                    metrics.MatchDismissal("refused-confirmed");
                }

                return refused;
            }

            if (isChip)
            {
                signal.Notify();
            }

            metrics.MatchDismissal("dismiss");
            return OperationResult<bool>.Ok(true);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            MainLog.DataAccessFailed(logger, exception.GetType().Name);
            return OperationResult<bool>.Unavailable(ResultCodes.DatabaseUnavailable);
        }
    }
}
