using System.Text.Json.Serialization;
using Main.Application.Listings.Search;
using Main.Domain.Listings;

namespace Main.Api.Features.Listings;

/// <summary>A page of the public search result.</summary>
/// <param name="Items">The listings of this page.</param>
/// <param name="Page">The 1-based page number.</param>
/// <param name="PageSize">The page size.</param>
/// <param name="Total">The number of Active listings that match the filters.</param>
internal sealed record ListingPageResponse(IReadOnlyList<ListingSummaryResponse> Items, int Page, int PageSize, int Total)
{
    public static ListingPageResponse From(ListingSearchResult result)
    {
        ArgumentNullException.ThrowIfNull(result);

        return new ListingPageResponse(
            [.. result.Items.Select(item => new ListingSummaryResponse(
                item.Id,
                item.Title,
                item.Type,
                item.Species,
                item.AreaText,
                item.OccurredOn,
                item.SightingOnly,
                item.ThumbnailPhotoId,
                item.ApproxDistanceKm,
                item.CreatedAt))],
            result.Page,
            result.PageSize,
            result.Total);
    }
}

/// <summary>
/// One listing in the public search result: what a card shows. No description, no contact value, no author and no coordinates; the
/// distance is computed from the approximate (about 300 m) public point.
/// </summary>
/// <param name="Id">The listing id.</param>
/// <param name="Title">The generated title.</param>
/// <param name="Type">Lost or Found.</param>
/// <param name="Species">The species.</param>
/// <param name="AreaText">The free-text area.</param>
/// <param name="OccurredOn">The day the pet was lost or found.</param>
/// <param name="SightingOnly">A sighting only (the finder does not hold the pet).</param>
/// <param name="ThumbnailPhotoId">The first photo, for the thumbnail; absent when the listing has none.</param>
/// <param name="ApproxDistanceKm">Kilometres from the search origin, one decimal; absent when the search has no origin.</param>
/// <param name="CreatedAt">When the listing was created (UTC).</param>
internal sealed record ListingSummaryResponse(
    Guid Id,
    string Title,
    ListingType Type,
    Species Species,
    string AreaText,
    DateOnly OccurredOn,
    bool SightingOnly,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? ThumbnailPhotoId,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? ApproxDistanceKm,
    DateTimeOffset CreatedAt);
