using Main.Application.Listings.Search;
using Main.Domain.Listings;
using Main.Infrastructure.Persistence.Configurations;
using Microsoft.EntityFrameworkCore;
using NetTopologySuite.Geometries;

namespace Main.Infrastructure.Persistence;

/// <summary>
/// The public search (US-4) over <see cref="ListingSearchRow"/>: only Active, not deleted listings, the filters of the query, and the
/// distance filter, sort and result all on the approximate public point (ADR-0015). The query builders are internal so that unit tests
/// can translate them to SQL text (never executed) and pin their shape.
/// </summary>
internal sealed class EfListingSearch(MainDbContext db) : IListingSearch
{
    public async Task<ListingSearchPage> SearchAsync(SearchListingsQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        var total = await Matching(query).CountAsync(cancellationToken);
        if (total == 0)
        {
            return new ListingSearchPage([], 0);
        }

        var items = await Page(query).ToListAsync(cancellationToken);
        return new ListingSearchPage(items, total);
    }

    /// <summary>The public listings that match every filter of the query (no ordering, no paging).</summary>
    internal IQueryable<ListingSearchRow> Matching(SearchListingsQuery query)
    {
        ArgumentNullException.ThrowIfNull(query);

        var rows = db.ListingSearch
            .AsNoTracking()
            .Where(row => row.Status == ListingStatus.Active && !row.IsDeleted);

        if (query.Type is { } type)
        {
            rows = rows.Where(row => row.Type == type);
        }

        if (query.Species is { } species)
        {
            rows = rows.Where(row => row.Species == species);
        }

        if (query.From is { } from)
        {
            rows = rows.Where(row => row.OccurredOn >= from);
        }

        if (query.To is { } to)
        {
            rows = rows.Where(row => row.OccurredOn <= to);
        }

        // Every word must appear in the description, breed, colour or area text. Contains is parameterised: a % or _ typed by the
        // visitor is data, never a wildcard.
        foreach (var word in query.Words())
        {
            var term = word;
            rows = rows.Where(row =>
                row.Description.Contains(term)
                || (row.Breed != null && row.Breed.Contains(term))
                || (row.Colour != null && row.Colour.Contains(term))
                || row.AreaText.Contains(term));
        }

        if (OriginOf(query) is { } origin)
        {
            var metres = query.RadiusKm!.Value * 1000d;
            rows = rows.Where(row => row.PublicLocation.IsWithinDistance(origin, metres));
        }

        return rows;
    }

    /// <summary>One page of the matching listings: newest first or nearest first, always with the id as tie-break.</summary>
    internal IQueryable<ListingSummaryRow> Page(SearchListingsQuery query)
    {
        var matching = Matching(query);
        var origin = OriginOf(query);

        IOrderedQueryable<ListingSearchRow> ordered = query.Sort == SearchSort.Distance && origin is not null
            ? matching.OrderBy(row => row.PublicLocation.Distance(origin)).ThenBy(row => row.Id)
            : matching.OrderByDescending(row => row.CreatedAt).ThenBy(row => row.Id);

        var paged = ordered.Skip((query.Page - 1) * query.PageSize).Take(query.PageSize);

        if (origin is null)
        {
            return paged.Select(row => new ListingSummaryRow(
                row.Id,
                row.Title,
                row.Type,
                row.Species,
                row.AreaText,
                row.OccurredOn,
                row.SightingOnly,
                db.ListingPhotos.Where(photo => photo.ListingId == row.Id).OrderBy(photo => photo.Position).Select(photo => (Guid?)photo.Id).FirstOrDefault(),
                null,
                row.CreatedAt));
        }

        return paged.Select(row => new ListingSummaryRow(
            row.Id,
            row.Title,
            row.Type,
            row.Species,
            row.AreaText,
            row.OccurredOn,
            row.SightingOnly,
            db.ListingPhotos.Where(photo => photo.ListingId == row.Id).OrderBy(photo => photo.Position).Select(photo => (Guid?)photo.Id).FirstOrDefault(),
            row.PublicLocation.Distance(origin),
            row.CreatedAt));
    }

    private static Point? OriginOf(SearchListingsQuery query) =>
        query.HasOrigin
            ? new Point(query.Longitude!.Value, query.Latitude!.Value) { SRID = SpatialReference.Wgs84 }
            : null;
}
