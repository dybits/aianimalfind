using System.Text.Json.Serialization;
using Main.Api.Features.Listings;
using Main.Application.Listings.Mine;
using Main.Domain.Listings;

namespace Main.Api.Features.MyListings;

/// <summary>A page of the caller's own listings.</summary>
/// <param name="Items">The listings of this page: Active first, then Closed and Removed, newest first inside each group.</param>
/// <param name="Page">The 1-based page number.</param>
/// <param name="PageSize">The page size.</param>
/// <param name="Total">The number of the caller's listings (deleted ones excluded).</param>
internal sealed record MyListingsPageResponse(IReadOnlyList<MyListingSummaryResponse> Items, int Page, int PageSize, int Total)
{
    public static MyListingsPageResponse From(MyListingsView view)
    {
        ArgumentNullException.ThrowIfNull(view);

        return new MyListingsPageResponse(
            [.. view.Items.Select(item => new MyListingSummaryResponse(
                item.Id, item.Title, item.Type, item.Species, item.Status, item.AreaText, item.OccurredOn, item.CloseReason, item.ThumbnailPhotoId, item.CreatedAt, item.RemovalReason, item.SightingOnly, item.WhereNowKind, item.NewMatchCount, RetentionResponse.Of(item.Status, item.RetentionDueAt, item.RetentionNoticeAt)))],
            view.Page,
            view.PageSize,
            view.Total);
    }
}

/// <summary>One of the caller's listings.</summary>
/// <param name="Id">The listing id.</param>
/// <param name="Title">The generated title.</param>
/// <param name="Type">Lost or Found.</param>
/// <param name="Species">The species.</param>
/// <param name="Status">Active, Closed or Removed.</param>
/// <param name="AreaText">The free-text area.</param>
/// <param name="OccurredOn">The day the pet was lost or found.</param>
/// <param name="CloseReason">Why the author closed the listing (Closed listings only).</param>
/// <param name="ThumbnailPhotoId">The first photo, for the thumbnail; absent when the listing has none.</param>
/// <param name="CreatedAt">When the listing was created (UTC).</param>
/// <param name="RemovalReason">The moderator's reason, for a listing that was removed (Removed listings only).</param>
/// <param name="SightingOnly">Found only: the finder saw the animal but did not take it (the UI label is "Sighting - not in custody").</param>
/// <param name="WhereNowKind">Found listings that are not a sighting: WithFinder, Shelter or VetClinic. Absent for Lost listings and sightings.</param>
/// <param name="NewMatchCount">How many live, not dismissed chip matches are newer than the last time the author looked at the matches of this listing (0 for a listing that is not Active or has no chip match). AI suggestions are not counted.</param>
/// <param name="Retention">Closed listings with a deletion date only (FEAT-028): when the listing is deleted automatically and whether the warning e-mail was sent.</param>
internal sealed record MyListingSummaryResponse(
    Guid Id,
    string Title,
    ListingType Type,
    Species Species,
    ListingStatus Status,
    string AreaText,
    DateOnly OccurredOn,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] CloseReason? CloseReason,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? ThumbnailPhotoId,
    DateTimeOffset CreatedAt,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? RemovalReason = null,
    bool SightingOnly = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] WhereNowKind? WhereNowKind = null,
    int NewMatchCount = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] RetentionResponse? Retention = null);
