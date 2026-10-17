using Main.Domain.Listings;

namespace Main.Application.Listings.Search;

/// <summary>How the search results are ordered.</summary>
public enum SearchSort
{
    /// <summary>Newest listing first (the default).</summary>
    Newest = 0,

    /// <summary>Nearest to the search origin first (needs an origin).</summary>
    Distance = 1,
}

/// <summary>
/// The request of <c>GET /api/listings</c>. Every filter is optional. The origin is the three values <paramref name="Latitude"/>,
/// <paramref name="Longitude"/> and <paramref name="RadiusKm"/> together or none of them.
/// </summary>
/// <param name="Type">Only Lost or only Found listings.</param>
/// <param name="Species">Only this species.</param>
/// <param name="From">The earliest day the pet was lost or found (inclusive).</param>
/// <param name="To">The latest day the pet was lost or found (inclusive).</param>
/// <param name="Text">Words (at most 5, all must match) searched in the description, breed, colour and area text.</param>
/// <param name="Latitude">The search origin, degrees north.</param>
/// <param name="Longitude">The search origin, degrees east.</param>
/// <param name="RadiusKm">The search radius in kilometres, 1 to 100.</param>
/// <param name="Sort">Newest first, or nearest first (needs an origin).</param>
/// <param name="Page">The 1-based page number, 1 to 100.</param>
/// <param name="PageSize">The page size, 1 to 50.</param>
public sealed record SearchListingsQuery(
    ListingType? Type = null,
    Species? Species = null,
    DateOnly? From = null,
    DateOnly? To = null,
    string? Text = null,
    double? Latitude = null,
    double? Longitude = null,
    double? RadiusKm = null,
    SearchSort Sort = SearchSort.Newest,
    int Page = 1,
    int PageSize = SearchListingsValidator.DefaultPageSize)
{
    /// <summary>Whether a search origin is given (all three origin values are set).</summary>
    public bool HasOrigin => Latitude is not null && Longitude is not null && RadiusKm is not null;

    /// <summary>The words of <see cref="Text"/>: split on white space, distinct (ignoring case), empty when there is no text.</summary>
    public IReadOnlyList<string> Words() => SearchListingsValidator.WordsOf(Text);
}
