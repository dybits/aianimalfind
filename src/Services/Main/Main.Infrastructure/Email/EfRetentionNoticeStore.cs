using Main.Application.Abstractions;
using Main.Application.Email;
using Main.Domain.Email;
using Main.Domain.Listings;
using Main.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Main.Infrastructure.Email;

/// <summary>
/// Records what became of a retention warning on the listings it covered (FEAT-028). The stamp and the deletion of the outbox row are <b>one transaction</b> (<see cref="IUnitOfWork"/>, inside the
/// connection's retry strategy), directly after the send. A listing changed meanwhile (an edit or a reopen) makes the save conflict: the unit is repeated with fresh rows up to three times. The real SQL is the
/// manual check M-28.2.
/// </summary>
internal sealed class EfRetentionNoticeStore(MainDbContext db, IUnitOfWork unitOfWork) : IRetentionNoticeStore
{
    private const int Attempts = 3;

    public async Task<bool> CompleteSentAsync(DueEmail email, IReadOnlyList<Guid> listingIds, DateTimeOffset sentAt, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(email);
        ArgumentNullException.ThrowIfNull(listingIds);

        for (var attempt = 1; ; attempt++)
        {
            var deleted = false;
            try
            {
                await unitOfWork.RunAsync(
                    async token =>
                    {
                        deleted = false;
                        foreach (var listing in await ByIds(listingIds).ToListAsync(token))
                        {
                            // Does nothing for a listing that was reopened, deleted or removed since the mail was built.
                            listing.MarkRetentionNotice(sentAt);
                        }

                        await unitOfWork.SaveChangesAsync(token);
                        deleted = await HeldRow(email.Id, email.LeaseUntil).ExecuteDeleteAsync(token) == 1;
                        return true;
                    },
                    cancellationToken);
                return deleted;
            }
            catch (ListingConcurrencyException) when (attempt < Attempts)
            {
                // Someone changed one of the listings between the read and the save: read again.
            }
        }
    }

    public async Task<int> MarkFailedAsync(Guid authorId, DateTimeOffset failedAt, CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            var stamped = 0;
            try
            {
                await unitOfWork.RunAsync(
                    async token =>
                    {
                        stamped = 0;
                        var window = await FailedWindow(authorId, failedAt).ToListAsync(token);
                        foreach (var listing in window)
                        {
                            listing.MarkRetentionNoticeFailed(failedAt);
                            stamped++;
                        }

                        await unitOfWork.SaveChangesAsync(token);
                        return true;
                    },
                    cancellationToken);
                return stamped;
            }
            catch (ListingConcurrencyException) when (attempt < Attempts)
            {
                // Read again.
            }
        }
    }

    /// <summary>The listings a sent mail covered (tracked: the stamp is written by the save).</summary>
    internal IQueryable<Listing> ByIds(IReadOnlyList<Guid> listingIds) =>
        db.Listings.Where(candidate => listingIds.Contains(candidate.Id));

    /// <summary>The author's Closed, not deleted, not yet warned listings in the window at <paramref name="failedAt"/> (tracked).</summary>
    internal IQueryable<Listing> FailedWindow(Guid authorId, DateTimeOffset failedAt) =>
        db.Listings.Where(listing => listing.AuthorId == authorId
            && listing.Status == ListingStatus.Closed
            && !listing.IsDeleted
            && listing.RetentionDueAt != null
            && listing.RetentionDueAt <= failedAt + ListingRetention.WarningLead
            && listing.RetentionNoticeAt == null);

    /// <summary>The outbox row, but only while it is not failed for good and <paramref name="leaseUntil"/> is still the lease on it (the same rule as the dispatcher's own deletes).</summary>
    internal IQueryable<EmailOutboxItem> HeldRow(long id, DateTimeOffset leaseUntil) =>
        db.EmailOutbox.Where(item => item.Id == id && item.FailedAt == null && item.LockedUntil == leaseUntil);
}
