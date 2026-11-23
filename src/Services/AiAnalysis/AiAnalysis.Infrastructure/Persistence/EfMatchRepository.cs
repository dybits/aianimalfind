using AiAnalysis.Application.Abstractions;
using AiAnalysis.Domain;
using Microsoft.EntityFrameworkCore;

namespace AiAnalysis.Infrastructure.Persistence;

/// <summary>
/// EF Core implementation of <see cref="IMatchRepository"/> (<c>ai.MatchCandidates</c>). Upserts and deletes read the affected rows with one query
/// and write them with one save (a batch), never one round trip per pair. The SQL is verified by the manual session.
/// </summary>
internal sealed class EfMatchRepository(AiDbContext db) : IMatchRepository
{
    public async Task<IReadOnlyList<MatchCandidate>> GetPairsOfAsync(Guid listingId, CancellationToken cancellationToken) =>
        await db.MatchCandidates.AsNoTracking()
            .Where(pair => pair.LostListingId == listingId || pair.FoundListingId == listingId)
            .ToListAsync(cancellationToken);

    public async Task UpsertAsync(IReadOnlyList<MatchCandidate> pairs, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(pairs);

        if (pairs.Count == 0)
        {
            return;
        }

        var existing = await ExistingAsync(pairs.Select(pair => (pair.LostListingId, pair.FoundListingId)), cancellationToken);
        foreach (var pair in pairs)
        {
            if (existing.TryGetValue((pair.LostListingId, pair.FoundListingId), out var row))
            {
                row.Update(pair);
            }
            else
            {
                db.MatchCandidates.Add(pair);
            }
        }

        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task DeleteAsync(IReadOnlyCollection<(Guid Lost, Guid Found)> pairs, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(pairs);

        if (pairs.Count == 0)
        {
            return;
        }

        var existing = await ExistingAsync(pairs, cancellationToken);
        db.MatchCandidates.RemoveRange(existing.Values);
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<Guid>> DeletePairsOfAsync(Guid listingId, CancellationToken cancellationToken)
    {
        var counterparts = await db.MatchCandidates.AsNoTracking()
            .Where(pair => pair.LostListingId == listingId || pair.FoundListingId == listingId)
            .Select(pair => pair.LostListingId == listingId ? pair.FoundListingId : pair.LostListingId)
            .ToListAsync(cancellationToken);

        if (counterparts.Count > 0)
        {
            await db.MatchCandidates
                .Where(pair => pair.LostListingId == listingId || pair.FoundListingId == listingId)
                .ExecuteDeleteAsync(cancellationToken);
        }

        return counterparts;
    }

    public async Task<IReadOnlyDictionary<Guid, IReadOnlyList<MatchCandidate>>> GetTopPairsAsync(IReadOnlyCollection<Guid> listingIds, int take, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(listingIds);

        var result = new Dictionary<Guid, IReadOnlyList<MatchCandidate>>();
        foreach (var id in listingIds.Distinct())
        {
            // Two index seeks (the Lost side and the Found side) merged by the database; at most `take` rows per listing.
            var rows = await TopPairsQuery(id, take).ToListAsync(cancellationToken);
            result[id] = rows;
        }

        return result;
    }

    /// <summary>The best pairs of one listing, best first, ties by the counterpart id.</summary>
    internal IQueryable<MatchCandidate> TopPairsQuery(Guid listingId, int take) =>
        db.MatchCandidates.AsNoTracking()
            .Where(pair => pair.LostListingId == listingId || pair.FoundListingId == listingId)
            .OrderByDescending(pair => pair.Score)
            .ThenBy(pair => pair.LostListingId == listingId ? pair.FoundListingId : pair.LostListingId)
            .Take(take);

    public async Task<IReadOnlyList<CounterpartDocRow>> GetProjectionRowsAsync(IReadOnlyCollection<Guid> listingIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(listingIds);

        var ids = listingIds.Distinct().ToList();
        return await db.Listings.AsNoTracking()
            .Where(listing => ids.Contains(listing.ListingId))
            .Select(listing => new CounterpartDocRow(
                listing.ListingId,
                listing.SourceVersion,
                listing.AnalysisState,
                listing.Notice,
                listing.Embedding != null ? listing.Embedding.ModelId : null,
                listing.Status))
            .ToListAsync(cancellationToken);
    }

    private async Task<Dictionary<(Guid, Guid), MatchCandidate>> ExistingAsync(IEnumerable<(Guid Lost, Guid Found)> pairs, CancellationToken cancellationToken)
    {
        var wanted = pairs.ToList();
        var lostIds = wanted.Select(pair => pair.Lost).Distinct().ToList();
        var foundIds = wanted.Select(pair => pair.Found).Distinct().ToList();
        var rows = await db.MatchCandidates
            .Where(pair => lostIds.Contains(pair.LostListingId) && foundIds.Contains(pair.FoundListingId))
            .ToListAsync(cancellationToken);
        var set = wanted.ToHashSet();
        return rows.Where(row => set.Contains((row.LostListingId, row.FoundListingId))).ToDictionary(row => (row.LostListingId, row.FoundListingId));
    }
}
