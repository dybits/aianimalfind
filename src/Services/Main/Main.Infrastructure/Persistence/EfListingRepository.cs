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
    }

    public Task<Listing?> GetForUpdateAsync(Guid listingId, CancellationToken cancellationToken) =>
        db.Listings.Include(listing => listing.Photos).FirstOrDefaultAsync(listing => listing.Id == listingId, cancellationToken);

    public Task<bool> ExistsAsync(Guid listingId, CancellationToken cancellationToken) =>
        db.Listings.AsNoTracking().AnyAsync(listing => listing.Id == listingId, cancellationToken);
}
