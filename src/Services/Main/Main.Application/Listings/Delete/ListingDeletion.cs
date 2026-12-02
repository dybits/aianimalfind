using Main.Application.Abstractions;
using Main.Application.ContactRequests;
using Main.Application.Listings.ChipMatching;
using Main.Application.MatchEmails;
using Main.Domain.Listings;

namespace Main.Application.Listings.Delete;

/// <summary>
/// The one soft delete of a listing, whoever starts it (FEAT-028, ADR-0039): the author through <see cref="DeleteListingHandler"/> and the retention rule through
/// <c>RetentionPass</c>. It runs inside the caller's unit of work and changes the listing, ends the contact requests about it (the Accepted consent record is erased),
/// deletes its match-mail ledger rows, queues the state document and - for an Active listing - fans out the lost chip match. The owner check stays with the caller; nothing
/// is saved here. After the commit the caller calls <see cref="Committed"/> and wakes the purge worker, which deletes the row for good.
/// </summary>
public sealed class ListingDeletion(
    IContactRequestLifecycle contactRequests,
    IOutbox outbox,
    ChipFanOut chipFanOut,
    IMatchNoticeStore? matchNotices = null)
{
    /// <summary>Soft-deletes <paramref name="listing"/> (not yet deleted) and returns the contact outcome the caller passes to <see cref="Committed"/> after the commit.</summary>
    public async Task<ContactLifecycleOutcome> DeleteAsync(Listing listing, DateTimeOffset now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(listing);

        // Delete() erases the chip: the old key and the old status are needed for the fan-out of an Active listing.
        var chipBefore = listing.ChipNumber;
        var wasActive = listing.Status == ListingStatus.Active;

        listing.Delete(now);

        // The requests about the listing end with it, and its Accepted ones (the consent record) are erased (BR-8, FEAT-011).
        var outcome = await contactRequests.OnListingLeftActiveAsync(listing.Id, now, ownerDeleted: true, cancellationToken);

        // FEAT-025: the match-mail ledger rows of the listing (both sides) and their queued mails go with it.
        if (matchNotices is not null)
        {
            await matchNotices.DeleteForListingAsync(listing.Id, cancellationToken);
        }

        outbox.AddListingStateChanged(listing.Id, now);
        if (wasActive)
        {
            await chipFanOut.OnLossAsync(listing.Id, listing.Type, listing.AuthorId, chipBefore, now, cancellationToken);
        }

        return outcome;
    }

    /// <summary>The work that follows a commit of <see cref="DeleteAsync"/> (wakes the e-mail dispatcher, counts, logs).</summary>
    public void Committed(ContactLifecycleOutcome outcome) => contactRequests.Committed(outcome);
}
