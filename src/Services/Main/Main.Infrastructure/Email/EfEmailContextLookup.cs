using Main.Application.Email;
using Main.Domain.ContactRequests;
using Main.Domain.Email;
using Main.Domain.Listings;
using Main.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Main.Infrastructure.Email;

/// <summary>
/// What an e-mail about a contact request says about its listing, read at send time (FEAT-011, ADR-0023): the public title of the target
/// listing, its type, the request's expiry and the request's origin (the match wording, FEAT-029). Nothing of this is stored in the outbox. No address is read here (the address lookup does that, and
/// only for a live account). A request or listing that is gone yields <see langword="null"/> and the mail is dropped without sending.
/// </summary>
internal sealed class EfEmailContextLookup(MainDbContext db, TimeProvider time) : IEmailContextLookup
{
    public Task<EmailContext?> FindAsync(Guid contactRequestId, EmailKind kind, CancellationToken cancellationToken) =>
        Context(contactRequestId, kind, time.GetUtcNow()).FirstOrDefaultAsync(cancellationToken);

    /// <summary>
    /// The title and the expiry of one request's target listing: public columns only - and only while the request still fits the mail.
    /// <see cref="EmailKind.ContactRequested"/>: the request is Open, not past its expiry, and the target is Active and not deleted (a
    /// withdrawn, cancelled, expired or removed request is not announced to the author, SEC-011P2-01). <see cref="EmailKind.ContactAccepted"/>:
    /// the request is Accepted. The other kinds only need the request and its listing to exist.
    /// </summary>
    internal IQueryable<EmailContext> Context(Guid contactRequestId, EmailKind kind, DateTimeOffset now)
    {
        var requests = db.ContactRequests.AsNoTracking().Where(request => request.Id == contactRequestId);
        requests = kind switch
        {
            EmailKind.ContactRequested => requests.Where(request => request.Status == ContactRequestStatus.Open && request.ExpiresAt > now),
            EmailKind.ContactAccepted => requests.Where(request => request.Status == ContactRequestStatus.Accepted),
            _ => requests,
        };

        var listings = db.Listings.AsNoTracking();
        if (kind == EmailKind.ContactRequested)
        {
            listings = listings.Where(listing => listing.Status == ListingStatus.Active && !listing.IsDeleted);
        }

        return from request in requests
               join listing in listings on request.TargetListingId equals listing.Id
               select new EmailContext(listing.Title, request.ExpiresAt, request.Origin, listing.Type);
    }
}
