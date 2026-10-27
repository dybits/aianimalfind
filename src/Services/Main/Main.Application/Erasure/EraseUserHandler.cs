using Main.Application.Abstractions;
using Main.Application.Observability;
using Main.Application.Results;
using Microsoft.Extensions.Logging;

namespace Main.Application.Erasure;

/// <summary>
/// <c>POST /internal/users/{userId}/erasure</c> (FEAT-010, ADR-0021): erases everything Main holds about a deleted Auth account.
/// <para>
/// One transaction under the user's quota lock (the same lock create and report take, so a write of that user either finishes first or
/// meets the tombstone): tombstone the author, hard-delete the listings of any status with their photos and the reports about them and
/// their <c>PhotoUploadedV1</c> messages (exact points), remove the comment of the user's own reports and the actor email of
/// the user's moderation actions, and record a <c>ListingErasedV1</c> message and a pending photo-folder erasure per listing.
/// After the commit the handler only signals the photo-folder retrier: the pending rows are already stored, and the retrier deletes the
/// Blob folders asynchronously (never inline in the HTTP request), so a slow or failing Blob Storage cannot hold up or fail the call.
/// </para>
/// Every step is idempotent: a repeated call (Auth retries until it gets an answer) finds nothing and answers zeros.
/// </summary>
public sealed class EraseUserHandler(
    IUserErasureStore store,
    IUnitOfWork unitOfWork,
    IOutbox outbox,
    IPhotoFolderErasureSignal signal,
    TimeProvider time,
    MainMetrics metrics,
    ILogger<EraseUserHandler> logger)
{
    public async Task<OperationResult<EraseUserResult>> HandleAsync(Guid userId, CancellationToken cancellationToken)
    {
        if (userId == Guid.Empty)
        {
            return OperationResult<EraseUserResult>.Invalid("userId", "userId.invalid");
        }

        var now = time.GetUtcNow();
        IReadOnlyList<Guid> erased = [];
        OperationResult<EraseUserResult>? denied = null;

        try
        {
            await unitOfWork.RunAsync(
                async token =>
                {
                    // The operation may run again after a transient fault: start from nothing every time.
                    erased = [];
                    denied = null;

                    if (!await unitOfWork.AcquireUserQuotaLockAsync(userId, token))
                    {
                        denied = OperationResult<EraseUserResult>.Conflict(ResultCodes.TryAgain);
                        return false;
                    }

                    await store.UpsertErasedAuthorAsync(userId, now, token);

                    var listingIds = await store.GetListingIdsAsync(userId, token);

                    // Order matters: the reports reference the listings (NO ACTION), the outbox rows are found through the listing ids.
                    await store.DeleteReportsOfAuthorListingsAsync(userId, token);
                    await store.DeletePhotoUploadedMessagesAsync(listingIds, token);
                    await store.DeleteListingsAsync(userId, token);
                    await store.NullReporterCommentsAsync(userId, token);
                    await store.NullActorEmailsAsync(userId, token);

                    await store.AddFolderErasuresAsync(listingIds, now, token);
                    foreach (var listingId in listingIds)
                    {
                        outbox.AddListingErased(listingId, now);
                    }

                    await unitOfWork.SaveChangesAsync(token);
                    erased = listingIds;
                    return true;
                },
                cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            MainLog.DataAccessFailed(logger, exception.GetType().Name);
            return OperationResult<EraseUserResult>.Unavailable(ResultCodes.DatabaseUnavailable);
        }

        if (denied is not null)
        {
            return denied;
        }

        // Committed: the data is gone and one pending folder row per listing is stored. The Blob folders are deleted by the retrier, not here.
        if (erased.Count > 0)
        {
            signal.Notify();
        }

        var pending = erased.Count;
        metrics.UserErased();
        MainLog.UserErased(logger, userId, erased.Count, pending);
        return OperationResult<EraseUserResult>.Ok(new EraseUserResult(erased.Count, pending));
    }
}
