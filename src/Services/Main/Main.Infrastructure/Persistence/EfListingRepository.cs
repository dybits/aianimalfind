using Main.Application.Abstractions;
using Main.Domain.Listings;

namespace Main.Infrastructure.Persistence;

internal sealed class EfListingRepository(MainDbContext db) : IListingRepository
{
    public void Add(Listing listing)
    {
        ArgumentNullException.ThrowIfNull(listing);

        // The photos are reached through the aggregate: adding the root tracks them as new rows too.
        db.Listings.Add(listing);
    }
}
