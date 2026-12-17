using Main.Application.Removal;
using Main.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Main.Infrastructure.Erasure;

/// <summary>
/// The read-only questions of the removal check over EF Core (FEAT-040, ADR-0043): three <c>AnyAsync</c> without tracking, no write, no new
/// index (the author, requester and author indexes of the contact requests already serve them). Main's model has no query filter, so a
/// soft-deleted listing that is not yet purged counts like any other. The SQL is verified by the manual check on LocalDB.
/// </summary>
internal sealed class EfRemovalCheckStore(MainDbContext db) : IRemovalCheckStore
{
    public Task<bool> HasListingAsync(Guid userId, CancellationToken cancellationToken) =>
        Listings(userId).AnyAsync(cancellationToken);

    public Task<bool> HasContactRequestAsync(Guid userId, CancellationToken cancellationToken) =>
        ContactRequests(userId).AnyAsync(cancellationToken);

    public Task<bool> IsVerifiedInMainAsync(Guid userId, CancellationToken cancellationToken) =>
        db.Authors.AsNoTracking().Where(author => author.UserId == userId && author.EmailVerified).AnyAsync(cancellationToken);

    /// <summary>The listings of the user of any status; the model has no filter, so deleted-not-purged rows are included.</summary>
    internal IQueryable<Guid> Listings(Guid userId) =>
        db.Listings.AsNoTracking().IgnoreQueryFilters().Where(listing => listing.AuthorId == userId).Select(listing => listing.Id);

    /// <summary>The contact requests in which the user is the requester or the author.</summary>
    internal IQueryable<Guid> ContactRequests(Guid userId) =>
        db.ContactRequests.AsNoTracking().Where(request => request.RequesterId == userId || request.AuthorId == userId).Select(request => request.Id);
}
