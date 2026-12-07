using AiAnalysis.Application.Abstractions;
using AiAnalysis.Application.Matching;
using AiAnalysis.Domain;
using Microsoft.EntityFrameworkCore;

namespace AiAnalysis.Infrastructure.Persistence;

/// <summary>
/// EF Core implementation of <see cref="IMatchTraitSource"/>: size and colours of a batch of listings in one read-only statement (primary-key
/// lookups, no tracking). Breed, markings and collar are never read. The SQL is verified by the manual session.
/// </summary>
internal sealed class EfMatchTraitSource(AiDbContext db) : IMatchTraitSource
{
    public async Task<IReadOnlyDictionary<Guid, ConflictTraits>> GetAsync(IReadOnlyCollection<Guid> listingIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(listingIds);

        if (listingIds.Count == 0)
        {
            return new Dictionary<Guid, ConflictTraits>();
        }

        var ids = listingIds.Distinct().ToList();
        var rows = await db.ListingTraits.AsNoTracking()
            .Where(traits => ids.Contains(traits.ListingId))
            .Select(traits => new
            {
                traits.ListingId,
                traits.Size,
                traits.SizeConfidence,
                Colours = traits.Colours.OrderBy(colour => colour.Ordinal).Select(colour => new { colour.Colour, colour.Confidence, colour.IsAlternative }).ToList(),
            })
            .ToListAsync(cancellationToken);

        return rows.ToDictionary(
            row => row.ListingId,
            row => new ConflictTraits(
                row.Size,
                row.SizeConfidence ?? 0,
                [.. row.Colours.Select(colour => new ColourTrait(colour.Colour, colour.Confidence, colour.IsAlternative))]));
    }
}
