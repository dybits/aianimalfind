using Main.Domain.Listings;
using NetTopologySuite.Geometries;

namespace Main.Infrastructure.Persistence;

/// <summary>
/// Read-only, keyless view of the public columns of <c>main.Listings</c> for the search (plan D3). It maps the approximate public point
/// as a native NetTopologySuite <see cref="Point"/> so that <c>Distance</c> and <c>IsWithinDistance</c> translate to <c>STDistance</c>
/// and stay sargable. The exact location, the chip number, the contact columns and the author are not part of it: a search query
/// cannot select them. It is excluded from migrations (a SQL query, not a table).
/// </summary>
internal sealed class ListingSearchRow
{
    public Guid Id { get; init; }

    public ListingType Type { get; init; }

    public Species Species { get; init; }

    public ListingStatus Status { get; init; }

    public bool IsDeleted { get; init; }

    public string Title { get; init; } = string.Empty;

    public string AreaText { get; init; } = string.Empty;

    /// <summary>The approximate (about 300 m grid) point; X = longitude, Y = latitude, SRID 4326.</summary>
    public Point PublicLocation { get; init; } = Point.Empty;

    public DateOnly OccurredOn { get; init; }

    public string Description { get; init; } = string.Empty;

    public string? Breed { get; init; }

    public string? Colour { get; init; }

    public bool SightingOnly { get; init; }

    public DateTimeOffset CreatedAt { get; init; }
}
