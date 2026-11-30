using Main.Application.Abstractions;
using Main.Application.ContactRequests;
using Main.Application.Listings.ChipMatching;
using Main.Application.Observability;
using Main.Application.Photos;
using Main.Application.Results;
using Main.Domain;
using Main.Domain.Listings;
using Microsoft.Extensions.Logging;

namespace Main.Application.Listings.Delete;

/// <summary><c>DELETE /api/listings/{id}</c>: the author deletes the listing (US-3). A soft delete; the photos are deleted from storage.</summary>
/// <param name="UserId">The token <c>sub</c>; must be the author, otherwise the answer is 404.</param>
/// <param name="ListingId">The listing from the route.</param>
public sealed record DeleteListingCommand(Guid UserId, Guid ListingId);

/// <summary>
/// Soft-deletes the listing in one transaction and, only after the commit, deletes the blobs of all its photos (a listing that cannot
/// come back has no use for them; a blob that stays behind after a storage failure is never served and is logged by id). Deleting a
/// listing that is already deleted, unknown or someone else's answers 404. The match-mail ledger rows of the listing are deleted in the same transaction (FEAT-025).
/// </summary>
public sealed class DeleteListingHandler(
    IUnitOfWork unitOfWork,
    IListingRepository listings,
    IContactRequestLifecycle contactRequests,
    IPhotoStore store,
    IOutbox outbox,
    IListingStateSignal signal,
    ChipFanOut chipFanOut,
    TimeProvider time,
    ILogger<DeleteListingHandler> logger,
    Main.Application.MatchEmails.IMatchNoticeStore? matchNotices = null)
{
    public async Task<OperationResult<bool>> HandleAsync(DeleteListingCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        var now = time.GetUtcNow();
        var photoIds = new List<Guid>();
        var deleted = false;
        var attempts = 0;
        var contactOutcome = default(ContactLifecycleOutcome);
        OperationResult<bool>? denied = null;

        try
        {
            await unitOfWork.RunAsync(
                async token =>
                {
                    attempts++;
                    deleted = false;
                    denied = null;
                    contactOutcome = default;

                    var listing = await listings.GetForUpdateAsync(command.ListingId, token);
                    if (listing is null || listing.AuthorId != command.UserId || (listing.IsDeleted && attempts == 1))
                    {
                        denied = OperationResult<bool>.NotFound();
                        return false;
                    }

                    photoIds.Clear();
                    photoIds.AddRange(listing.Photos.Select(photo => photo.Id));
                    if (listing.IsDeleted)
                    {
                        // A retry after a lost commit answer: this request's own delete is already stored. That is success, and the blobs still go.
                        deleted = true;
                        return false;
                    }

                    // Delete() erases the chip: the old key and the old status are needed for the fan-out of an Active listing.
                    var chipBefore = listing.ChipNumber;
                    var wasActive = listing.Status == ListingStatus.Active;

                    listing.Delete(now);

                    // The requests about the listing end with it, and its Accepted ones (the consent record) are erased (BR-8, FEAT-011).
                    contactOutcome = await contactRequests.OnListingLeftActiveAsync(listing.Id, now, ownerDeleted: true, token);
                    // FEAT-025: the match-mail ledger rows of the listing (both sides) and their queued mails go with it.
                    if (matchNotices is not null)
                    {
                        await matchNotices.DeleteForListingAsync(listing.Id, token);
                    }

                    outbox.AddListingStateChanged(listing.Id, now);
                    if (wasActive)
                    {
                        await chipFanOut.OnLossAsync(listing.Id, listing.Type, listing.AuthorId, chipBefore, now, token);
                    }

                    await unitOfWork.SaveChangesAsync(token);
                    deleted = true;
                    return true;
                },
                cancellationToken);
        }
        catch (DomainException exception)
        {
            return ListingFailures.From<bool>(exception);
        }
        catch (ListingConcurrencyException)
        {
            return OperationResult<bool>.Conflict(DomainErrorCodes.ListingModified);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            MainLog.CreateFailed(logger, command.UserId, exception.GetType().Name);
            return OperationResult<bool>.Unavailable(ResultCodes.DatabaseUnavailable);
        }

        if (!deleted)
        {
            return denied ?? OperationResult<bool>.Unavailable(ResultCodes.DatabaseUnavailable);
        }

        contactRequests.Committed(contactOutcome);
        signal.Notify();

        // Committed: the blobs go now, best effort and independent of the request's cancellation.
        foreach (var photoId in photoIds)
        {
            try
            {
                await store.DeleteAsync(command.ListingId, photoId, CancellationToken.None);
            }
            catch (PhotoStoreUnavailableException exception)
            {
                MainLog.BlobCleanupFailed(logger, command.ListingId, photoId, exception.GetType().Name);
            }
        }

        MainLog.ListingChanged(logger, command.ListingId, command.UserId, "deleted");
        return OperationResult<bool>.Ok(true);
    }
}
