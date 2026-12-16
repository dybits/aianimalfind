using System.Globalization;
using System.Text;

namespace AIAnimalFind.Web.Main;

/// <summary>
/// The search a visitor asked for, already read and typed by the page. The query string sent to Main (and the paging links of the
/// page) are built from these values only - never from the raw text of the request - so an unknown or hostile parameter can never be
/// forwarded.
/// </summary>
/// <param name="Type">Lost or Found (null = both).</param>
/// <param name="Species">Dog, Cat, Bird or Other (null = all).</param>
/// <param name="From">Earliest date.</param>
/// <param name="To">Latest date.</param>
/// <param name="Text">Free text (up to 5 words, 100 characters).</param>
/// <param name="Latitude">Search origin latitude.</param>
/// <param name="Longitude">Search origin longitude.</param>
/// <param name="RadiusKm">Search radius in kilometres.</param>
/// <param name="Sort">newest or distance.</param>
/// <param name="Page">1-based page.</param>
/// <param name="PageSize">Cards per page.</param>
internal sealed record SearchListingsRequest(
    string? Type = null,
    string? Species = null,
    DateOnly? From = null,
    DateOnly? To = null,
    string? Text = null,
    double? Latitude = null,
    double? Longitude = null,
    double? RadiusKm = null,
    string? Sort = null,
    int Page = 1,
    int PageSize = SearchListingsRequest.DefaultPageSize)
{
    public const int DefaultPageSize = 20;

    /// <summary>The last page Main serves.</summary>
    public const int MaxPage = 100;

    /// <summary>The values a visitor may choose for the type filter.</summary>
    public static readonly IReadOnlyList<string> Types = ["Lost", "Found"];

    /// <summary>The values a visitor may choose for the species filter.</summary>
    public static readonly IReadOnlyList<string> SpeciesNames = ["Dog", "Cat", "Bird", "Other"];

    /// <summary>The sort orders.</summary>
    public static readonly IReadOnlyList<string> Sorts = ["newest", "distance"];

    /// <summary>All three origin values are set.</summary>
    public bool HasOrigin => Latitude is not null && Longitude is not null && RadiusKm is not null;

    /// <summary>True when a filter other than paging is set (the filter panel starts open).</summary>
    public bool HasFilters => Type is not null || Species is not null || From is not null || To is not null || Text is not null
        || Latitude is not null || Longitude is not null || RadiusKm is not null || Sort is not null;

    /// <summary>Any part of the search point is set.</summary>
    public bool HasPoint => Latitude is not null || Longitude is not null || RadiusKm is not null;

    // The same search without one value, on the first page: the target of a filter chip.
    public SearchListingsRequest WithoutType() => this with { Type = null, Page = 1 };

    public SearchListingsRequest WithoutSpecies() => this with { Species = null, Page = 1 };

    public SearchListingsRequest WithoutFrom() => this with { From = null, Page = 1 };

    public SearchListingsRequest WithoutTo() => this with { To = null, Page = 1 };

    public SearchListingsRequest WithoutText() => this with { Text = null, Page = 1 };

    /// <summary>Clears the point and the radius together; a sort by distance means nothing without a point, so it goes too.</summary>
    public SearchListingsRequest WithoutPoint() => this with
    {
        Latitude = null,
        Longitude = null,
        RadiusKm = null,
        Sort = string.Equals(Sort, "distance", StringComparison.Ordinal) ? null : Sort,
        Page = 1,
    };

    /// <summary>The radius a place link uses when the search has none yet (the default of Main, in km).</summary>
    public const double DefaultPlaceRadiusKm = 10;

    /// <summary>
    /// The address of this search started from a place (a suggestion of the address search without JavaScript): the current filters kept, the
    /// point rounded to 3 decimals (about 100 m, as the search has always had it), the current radius or 10 km, sorted by distance, first page.
    /// Built from typed values only: the address the person typed is never part of it.
    /// </summary>
    public string PlaceLink(double latitude, double longitude)
    {
        var moved = this with
        {
            Latitude = Round3(latitude),
            Longitude = Round3(longitude),
            RadiusKm = RadiusKm ?? DefaultPlaceRadiusKm,
            Sort = "distance",
            Page = 1,
        };
        return "/listings?" + moved.ToQueryString(1);
    }

    /// <summary>
    /// The "Browse all" link of the nearby block (FEAT-035): the search for the species around the PUBLIC point (rounded to 3 decimals, as in <see cref="PlaceLink"/>) with the
    /// radius of the block, on the first page. Built from typed values only.
    /// </summary>
    public static string NearbyLink(string species, double latitude, double longitude, double radiusKm) =>
        "/listings?" + new SearchListingsRequest(Species: species, Latitude: Round3(latitude), Longitude: Round3(longitude), RadiusKm: radiusKm).ToQueryString(1);

    private static double Round3(double value) => Math.Round(value, 3, MidpointRounding.AwayFromZero) + 0.0;

    /// <summary>The query string (without the leading <c>?</c>): present values only, invariant formatting, every value escaped.</summary>
    public string ToQueryString() => ToQueryString(Page, includePageSize: true);

    /// <summary>The query string of the same search on another page, for the Previous and Next links (the page size is the default and is left out).</summary>
    public string ToQueryString(int page, bool includePageSize = false)
    {
        var parts = new StringBuilder();

        void Add(string name, string? value)
        {
            if (value is null)
            {
                return;
            }

            if (parts.Length > 0)
            {
                parts.Append('&');
            }

            parts.Append(name).Append('=').Append(Uri.EscapeDataString(value));
        }

        Add("type", Type);
        Add("species", Species);
        Add("from", From?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        Add("to", To?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        Add("q", Text);
        Add("lat", Latitude?.ToString("R", CultureInfo.InvariantCulture));
        Add("lon", Longitude?.ToString("R", CultureInfo.InvariantCulture));
        Add("radiusKm", RadiusKm?.ToString("R", CultureInfo.InvariantCulture));
        Add("sort", Sort);
        Add("page", page.ToString(CultureInfo.InvariantCulture));
        if (includePageSize)
        {
            Add("pageSize", PageSize.ToString(CultureInfo.InvariantCulture));
        }

        return parts.ToString();
    }
}
