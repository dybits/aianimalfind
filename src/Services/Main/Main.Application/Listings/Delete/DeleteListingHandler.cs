using Main.Application.Abstractions;
using Main.Application.ContactRequests;
using Main.Application.Listings.ChipMatching;
using Main.Application.Listings.Retention;
using Main.Application.Observability;
using Main.Application.Results;
using Main.Domain;
using Main.Domain.Listings;
using Microsoft.Extensions.Logging;

namespace Main.Application.Listings.Delete;

/// <summary><c>DELETE /api/listings/{id}</c>: the author deletes the listing (US-3). A soft delete that hides it at once; the purge worker deletes it for good (FEAT-028).</summary>
/// <param name="UserId">The token <c>sub</c>; must be the author, otherwise the answer is 404.</param>
/// <param name="ListingId">The listing from the route.</param>
public sealed record DeleteListingCommand(Guid UserId, Guid ListingId);

/// <summary>
/// Soft-deletes the listing in one transaction: it disappears everywhere at once, its contact requests end, its match-mail ledger rows go (FEAT-025) and the
/// AI service is told. After the commit the <see cref="IListingRetentionSignal"/> wakes the purge worker, which deletes the row, its photos (through the durable
/// photo-folder erasure), its AI data and everything that points at it within minutes (FEAT-028, ADR-0039); the handler no longer deletes photo blobs itself.
/// Deleting a listing that is already deleted, unknown or someone else's answers 404 (a repeat is indistinguishable from an unknown id).
/// </summary>
public sealed class DeleteListingHandler(
    IUnitOfWork unitOfWork,
    IListingRepository listings,
    IContactRequestLifecycle contactRequests,
    IOutbox outbox,
    IListingStateSignal signal,
    ChipFanOut chipFanOut,
    TimeProvider time,
    ILogger<DeleteListingHandler> logger,
    Main.Application.MatchEmails.IMatchNoticeStore? matchNotices = null,
    IListingRetentionSignal? retentionSignal = null)
{
    public async Task<OperationResult<bool>> HandleAsync(DeleteListingCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        var now = time.GetUtcNow();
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

                    if (listing.IsDeleted)
                    {
                        // A retry after a lost commit answer: this request's own delete is already stored. That is success.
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

        // Committed: the purge worker deletes the row, the photo folder and the AI data (it also finds the row after a restart or an outage).
        retentionSignal?.Notify();

        MainLog.ListingChanged(logger, command.ListingId, command.UserId, "deleted");
        return OperationResult<bool>.Ok(true);
    }
}
