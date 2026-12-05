using Main.Application.Listings.Matches;
using Main.Domain.Matching;
using Microsoft.EntityFrameworkCore;

namespace Main.Infrastructure.Persistence;

/// <summary>
/// The confirmations of matches (<c>main.MatchConfirmations</c>, FEAT-029). Reads are not tracked; a new row is tracked and written by the caller's unit-of-work save,
/// in the same transaction as the contact request it belongs to.
/// </summary>
internal sealed class EfMatchConfirmations(MainDbContext db) : IMatchConfirmations
{
    public Task<MatchConfirmation?> GetAsync(Guid listingId, Guid counterpartListingId, CancellationToken cancellationToken) =>
        One(listingId, counterpartListingId).FirstOrDefaultAsync(cancellationToken);

    public void Add(MatchConfirmation confirmation)
    {
        ArgumentNullException.ThrowIfNull(confirmation);
        db.MatchConfirmations.Add(confirmation);
    }

    public async Task<IReadOnlyDictionary<Guid, DateTimeOffset>> GetManyAsync(Guid listingId, IReadOnlyCollection<Guid> counterpartIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(counterpartIds);

        if (counterpartIds.Count == 0)
        {
            return new Dictionary<Guid, DateTimeOffset>();
        }

        var rows = await Many(listingId, [.. counterpartIds]).ToListAsync(cancellationToken);
        return rows.ToDictionary(row => row.CounterpartListingId, row => row.ConfirmedAt);
    }

    internal IQueryable<MatchConfirmation> One(Guid listingId, Guid counterpartListingId) =>
        db.MatchConfirmations.AsNoTracking()
            .Where(confirmation => confirmation.ListingId == listingId && confirmation.CounterpartListingId == counterpartListingId);

    internal IQueryable<ConfirmationRow> Many(Guid listingId, Guid[] counterpartIds) =>
        db.MatchConfirmations.AsNoTracking()
            .Where(confirmation => confirmation.ListingId == listingId && counterpartIds.Contains(confirmation.CounterpartListingId))
            .Select(confirmation => new ConfirmationRow(confirmation.CounterpartListingId, confirmation.ConfirmedAt));
}

/// <summary>One confirmed counterpart and when the author first confirmed it.</summary>
internal sealed record ConfirmationRow(Guid CounterpartListingId, DateTimeOffset ConfirmedAt);
