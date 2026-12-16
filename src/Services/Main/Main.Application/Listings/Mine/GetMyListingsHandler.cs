using FluentValidation;
using Main.Application.Abstractions;
using Main.Application.Results;
using Main.Domain.Listings;

namespace Main.Application.Listings.Mine;

/// <summary>The request of <c>GET /api/my/listings</c>.</summary>
/// <param name="UserId">The token <c>sub</c> of the caller: the only listings ever returned are theirs.</param>
/// <param name="Page">The 1-based page number (1 to 1000).</param>
/// <param name="PageSize">The page size (1 to 50).</param>
public sealed record GetMyListingsQuery(Guid UserId, int Page, int PageSize);

/// <summary>Validates <see cref="GetMyListingsQuery"/>: page 1 to 1000, size 1 to 50 (error codes, no user text).</summary>
public sealed class GetMyListingsValidator : AbstractValidator<GetMyListingsQuery>
{
    public const int MaxPage = 1000;
    public const int MaxPageSize = 50;

    public GetMyListingsValidator()
    {
        RuleFor(query => query.Page).InclusiveBetween(1, MaxPage).OverridePropertyName("page").WithMessage("page.out-of-range");
        RuleFor(query => query.PageSize).InclusiveBetween(1, MaxPageSize).OverridePropertyName("pageSize").WithMessage("pageSize.out-of-range");
    }
}

/// <summary>One line of the caller's listing list.</summary>
public sealed record MyListingSummary(
    Guid Id,
    string Title,
    ListingType Type,
    Species Species,
    ListingStatus Status,
    string AreaText,
    DateOnly OccurredOn,
    CloseReason? CloseReason,
    Guid? ThumbnailPhotoId,
    DateTimeOffset CreatedAt,
    string? RemovalReason = null,
    bool SightingOnly = false,
    WhereNowKind? WhereNowKind = null,
    int NewMatchCount = 0,
    DateTimeOffset? RetentionDueAt = null,
    DateTimeOffset? RetentionNoticeAt = null);

/// <summary>A page of the caller's listings.</summary>
public sealed record MyListingsView(IReadOnlyList<MyListingSummary> Items, int Page, int PageSize, int Total);

/// <summary>
/// <c>GET /api/my/listings</c> (minimal for PR 1, US-3/S9): the caller's own listings, Active first, then the rest, newest first inside each group, every status, soft-deleted ones
/// excluded. The user id comes from the token, never from the request, so nobody can ask for another user's list.
/// </summary>
public sealed class GetMyListingsHandler(IValidator<GetMyListingsQuery> validator, IListingQueries queries)
{
    public async Task<OperationResult<MyListingsView>> HandleAsync(GetMyListingsQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        var validation = await validator.ValidateAsync(query, cancellationToken);
        if (!validation.IsValid)
        {
            return OperationResult<MyListingsView>.Invalid(ValidationErrors.From(validation));
        }

        var page = await queries.GetMyListingsAsync(query.UserId, query.Page, query.PageSize, cancellationToken);
        var items = page.Items
            .Select(row => new MyListingSummary(
                row.Id, row.Title, row.Type, row.Species, row.Status, row.AreaText, row.OccurredOn, row.CloseReason, row.ThumbnailPhotoId, row.CreatedAt, row.RemovalReason, row.SightingOnly, row.WhereNowKind, row.NewMatchCount, row.RetentionDueAt, row.RetentionNoticeAt))
            .ToList();

        return OperationResult<MyListingsView>.Ok(new MyListingsView(items, query.Page, query.PageSize, page.Total));
    }
}
