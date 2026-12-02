using Main.Application.Abstractions;
using Main.Domain.Listings;
using Microsoft.EntityFrameworkCore;

namespace Main.Infrastructure.Persistence;

internal sealed class EfListingRepository(MainDbContext db) : IListingRepository
{
    public void Add(Listing listing)
    {
        ArgumentNullException.ThrowIfNull(listing);

        // The photos are reached through the aggregate: adding the root tracks them as new rows too.
        db.Listings.Add(listing);

        // FEAT-028: the creation ledger the daily cap counts is written by the same save, so a deleted listing still counts for 24 hours.
        db.ListingCreations.Add(ListingCreation.Record(listing.Id, listing.AuthorId, listing.CreatedAt));
    }

    public Task<Listing?> GetForUpdateAsync(Guid listingId, CancellationToken cancellationToken) =>
        db.Listings.Include(listing => listing.Photos).FirstOrDefaultAsync(listing => listing.Id == listingId, cancellationToken);

    public Task<bool> ExistsAsync(Guid listingId, CancellationToken cancellationToken) =>
        db.Listings.AsNoTracking().AnyAsync(listing => listing.Id == listingId, cancellationToken);
}
