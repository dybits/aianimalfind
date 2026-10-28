using Main.Application.Email;
using Main.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Main.Infrastructure.Email;

/// <summary>
/// What an e-mail about a contact request says about its listing, read at send time (FEAT-011, ADR-0023): the public title of the target
/// listing and the request's expiry. Nothing of this is stored in the outbox. No address is read here (the address lookup does that, and
/// only for a live account). A request or listing that is gone yields <see langword="null"/> and the mail is dropped without sending.
/// </summary>
internal sealed class EfEmailContextLookup(MainDbContext db) : IEmailContextLookup
{
    public Task<EmailContext?> FindAsync(Guid contactRequestId, CancellationToken cancellationToken) =>
        Context(contactRequestId).FirstOrDefaultAsync(cancellationToken);

    /// <summary>The title and the expiry of one request's target listing: public columns only.</summary>
    internal IQueryable<EmailContext> Context(Guid contactRequestId) =>
        from request in db.ContactRequests.AsNoTracking()
        where request.Id == contactRequestId
        join listing in db.Listings.AsNoTracking() on request.TargetListingId equals listing.Id
        select new EmailContext(listing.Title, request.ExpiresAt);
}
