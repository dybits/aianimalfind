using Main.Domain.Listings;

namespace Main.Application.Listings.Search;

/// <summary>
/// The search side of listings: one page of the public (Active, not deleted) listings that match a validated query. The distance filter,
/// the distance sort and the returned distance all use the approximate public point (ADR-0015), never the exact one.
/// </summary>
public interface IListingSearch
{
    /// <summary>Runs one page query and one count query.</summary>
    Task<ListingSearchPage> SearchAsync(SearchListingsQuery query, CancellationToken cancellationToken);
}

/// <summary>One line of the search result as the store returns it.</summary>
/// <param name="Id">The listing id.</param>
/// <param name="Title">The generated title.</param>
/// <param name="Type">Lost or Found.</param>
/// <param name="Species">The species.</param>
/// <param name="AreaText">The free-text area.</param>
/// <param name="OccurredOn">The day the pet was lost or found.</param>
/// <param name="SightingOnly">A sighting only (the finder does not hold the pet).</param>
/// <param name="ThumbnailPhotoId">The first photo, when the listing has one.</param>
/// <param name="DistanceMetres">Metres from the search origin to the public point (null without an origin).</param>
/// <param name="CreatedAt">When the listing was created.</param>
public sealed record ListingSummaryRow(
    Guid Id,
    string Title,
    ListingType Type,
    Species Species,
    string AreaText,
    DateOnly OccurredOn,
    bool SightingOnly,
    Guid? ThumbnailPhotoId,
    double? DistanceMetres,
    DateTimeOffset CreatedAt);

/// <summary>A page of <see cref="ListingSummaryRow"/> and the number of listings that match.</summary>
public sealed record ListingSearchPage(IReadOnlyList<ListingSummaryRow> Items, int Total);
