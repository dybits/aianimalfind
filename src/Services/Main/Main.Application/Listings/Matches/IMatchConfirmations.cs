using Main.Domain.Matching;

namespace Main.Application.Listings.Matches;

/// <summary>The matches an author confirmed (<c>main.MatchConfirmations</c>, FEAT-029): one row per side and pair, the first confirmation time is kept.</summary>
public interface IMatchConfirmations
{
    /// <summary>The confirmation of the pair (not tracked), or <see langword="null"/>.</summary>
    Task<MatchConfirmation?> GetAsync(Guid listingId, Guid counterpartListingId, CancellationToken cancellationToken);

    /// <summary>Starts tracking a new row; it is written by the unit of work's save in the caller's transaction. A second row for the same pair violates the key.</summary>
    void Add(MatchConfirmation confirmation);

    /// <summary>The confirmation time per counterpart for the ones the listing's author confirmed (counterparts without a confirmation are not in the answer).</summary>
    Task<IReadOnlyDictionary<Guid, DateTimeOffset>> GetManyAsync(Guid listingId, IReadOnlyCollection<Guid> counterpartIds, CancellationToken cancellationToken);
}
