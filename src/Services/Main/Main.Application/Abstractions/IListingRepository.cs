using Main.Domain.Listings;

namespace Main.Application.Abstractions;

/// <summary>The write side of listings: the aggregate is loaded and stored through this port (reads use <see cref="IListingQueries"/>).</summary>
public interface IListingRepository
{
    /// <summary>Starts tracking a new listing with its photos. Nothing is written before <see cref="IUnitOfWork.SaveChangesAsync"/>.</summary>
    void Add(Listing listing);
}
