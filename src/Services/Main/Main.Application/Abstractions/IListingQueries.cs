using Main.Domain.Listings;

namespace Main.Application.Abstractions;

/// <summary>
/// The read side of listings (plan D1): <c>AsNoTracking</c> projections with plain values. The visibility rules are applied by the
/// handlers on top of these rows (<c>ListingVisibility</c>), so the public projection never even selects the exact location, the chip
/// number or a phone number.
/// </summary>
public interface IListingQueries
{
    /// <summary>The public columns of a listing in any status (deleted ones too, flagged), or <see langword="null"/> when the id is unknown.</summary>
    Task<PublicListingRow?> GetPublicAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>The author-only columns of the listing, or <see langword="null"/> when it does not exist or belongs to someone else.</summary>
    Task<AuthorOnlyRow?> GetAuthorOnlyAsync(Guid id, Guid authorId, CancellationToken cancellationToken);

    /// <summary>The facts the photo visibility needs, or <see langword="null"/> when the listing has no such photo.</summary>
    Task<PhotoAccessRow?> GetPhotoAccessAsync(Guid listingId, Guid photoId, CancellationToken cancellationToken);

    /// <summary>One page of the author's listings, Active first, then the rest, newest first inside each group, soft-deleted ones excluded.</summary>
    Task<MyListingsPage> GetMyListingsAsync(Guid authorId, int page, int pageSize, CancellationToken cancellationToken);

    /// <summary>The account email snapshot of an author (staff view only), or <see langword="null"/> when none is stored.</summary>
    Task<string?> GetAuthorEmailAsync(Guid authorId, CancellationToken cancellationToken);
}

/// <summary>A photo of a listing as the gallery needs it.</summary>
public sealed record PhotoRef(Guid Id, int Position);

/// <summary>
/// The columns every viewer may see (plus the ones the visibility policy needs). Note: no exact location, no chip number.
/// <c>AuthorContactable</c> is false when the author's account is erased (FEAT-011): nobody can ask them for contact.
/// </summary>
public sealed record PublicListingRow(
    Guid Id,
    Guid AuthorId,
    ListingType Type,
    Species Species,
    ListingStatus Status,
    bool IsDeleted,
    string Title,
    string AreaText,
    double PublicLatitude,
    double PublicLongitude,
    int RadiusMetres,
    DateOnly OccurredOn,
    string Description,
    string? Breed,
    string? Colour,
    AnimalSize? Size,
    CollarInfo Collar,
    bool HasChip,
    bool SightingOnly,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    IReadOnlyList<PhotoRef> Photos,
    WhereNowKind? WhereNow = null,
    string? WhereNowName = null,
    bool AuthorContactable = true);

/// <summary>The extra columns of the author's own view.</summary>
public sealed record AuthorOnlyRow(
    double ExactLatitude,
    double ExactLongitude,
    string? ChipNumber,
    CloseReason? CloseReason,
    DateTimeOffset? ClosedAt,
    string? RemovalReason,
    DateTimeOffset? RemovedAt,
    byte[] Version,
    int RadiusMetres = 0,
    DateTimeOffset? RetentionDueAt = null,
    DateTimeOffset? RetentionNoticeAt = null);

/// <summary>What decides whether a photo may be served.</summary>
public sealed record PhotoAccessRow(Guid AuthorId, ListingStatus Status, bool IsDeleted);

/// <summary>One line of the author's listing list.</summary>
public sealed record MyListingRow(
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

/// <summary>A page of <see cref="MyListingRow"/> and the total number of the author's listings.</summary>
public sealed record MyListingsPage(IReadOnlyList<MyListingRow> Items, int Total);
