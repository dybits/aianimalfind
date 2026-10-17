using FluentValidation;
using Main.Application.Observability;
using Main.Application.Results;
using Main.Domain.Listings;

namespace Main.Application.Listings.Search;

/// <summary>
/// One line of the public search result. No description, no contact value, no author and no exact point: only what a card shows.
/// </summary>
/// <param name="Id">The listing id.</param>
/// <param name="Title">The generated title.</param>
/// <param name="Type">Lost or Found.</param>
/// <param name="Species">The species.</param>
/// <param name="AreaText">The free-text area.</param>
/// <param name="OccurredOn">The day the pet was lost or found.</param>
/// <param name="SightingOnly">A sighting only.</param>
/// <param name="ThumbnailPhotoId">The first photo, when there is one.</param>
/// <param name="ApproxDistanceKm">Kilometres from the search origin, one decimal, computed from the public (about 300 m) point; null without an origin.</param>
/// <param name="CreatedAt">When the listing was created (UTC).</param>
public sealed record ListingSummary(
    Guid Id,
    string Title,
    ListingType Type,
    Species Species,
    string AreaText,
    DateOnly OccurredOn,
    bool SightingOnly,
    Guid? ThumbnailPhotoId,
    double? ApproxDistanceKm,
    DateTimeOffset CreatedAt);

/// <summary>A page of the public search result.</summary>
public sealed record ListingSearchResult(IReadOnlyList<ListingSummary> Items, int Page, int PageSize, int Total);

/// <summary><c>GET /api/listings</c> (US-4): validates the query, runs the search and maps the rows to the public summary.</summary>
public sealed class SearchListingsHandler(
    IValidator<SearchListingsQuery> validator,
    IListingSearch search,
    MainMetrics metrics,
    TimeProvider time)
{
    public async Task<OperationResult<ListingSearchResult>> HandleAsync(SearchListingsQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        var started = time.GetTimestamp();

        var validation = await validator.ValidateAsync(query, cancellationToken);
        if (!validation.IsValid)
        {
            return OperationResult<ListingSearchResult>.Invalid(ValidationErrors.From(validation));
        }

        var page = await search.SearchAsync(query, cancellationToken);
        var items = page.Items
            .Select(row => new ListingSummary(
                row.Id,
                row.Title,
                row.Type,
                row.Species,
                row.AreaText,
                row.OccurredOn,
                row.SightingOnly,
                row.ThumbnailPhotoId,
                ToKilometres(row.DistanceMetres),
                row.CreatedAt))
            .ToList();

        metrics.SearchCompleted(time.GetElapsedTime(started));
        return OperationResult<ListingSearchResult>.Ok(new ListingSearchResult(items, query.Page, query.PageSize, page.Total));
    }

    /// <summary>Metres to kilometres rounded to one decimal (the public point is already only accurate to about 300 m).</summary>
    internal static double? ToKilometres(double? metres) =>
        metres is { } value ? Math.Round(value / 1000d, 1, MidpointRounding.AwayFromZero) : null;
}
