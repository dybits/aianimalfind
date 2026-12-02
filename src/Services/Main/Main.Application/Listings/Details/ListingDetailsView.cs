using Main.Application.Abstractions;
using Main.Domain.Listings;

namespace Main.Application.Listings.Details;

/// <summary>
/// A listing as one viewer may see it. <see cref="AuthorOnly"/> is <see langword="null"/> for every viewer but the author, so a public
/// view cannot carry an exact location, a chip number or a version by accident: those values do not exist in it. The approximate
/// location is the grid-snapped public point (ADR-0015). Never contains the author id or email.
/// </summary>
public sealed record ListingDetailsView(
    Guid Id,
    string Title,
    ListingType Type,
    Species Species,
    ListingStatus Status,
    string AreaText,
    double ApproximateLatitude,
    double ApproximateLongitude,
    int ApproximateRadiusMetres,
    DateOnly OccurredOn,
    string Description,
    string? Breed,
    string? Colour,
    AnimalSize? Size,
    CollarInfo Collar,
    bool HasChip,
    bool SightingOnly,
    IReadOnlyList<PhotoRef> Photos,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    bool IsAuthor,
    AuthorOnlyView? AuthorOnly,
    bool IsStaff = false,
    StaffOnlyView? StaffOnly = null,
    WhereNowKind? WhereNow = null,
    string? WhereNowName = null,
    bool Contactable = true,
    bool? ChipMatchFound = null);

/// <summary>What only the author sees of a listing.</summary>
public sealed record AuthorOnlyView(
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

/// <summary>What only staff see of a listing (never the version: that is the author's). The author's email is personal data: never logged.</summary>
public sealed record StaffOnlyView(
    double ExactLatitude,
    double ExactLongitude,
    int RadiusMetres,
    string? ChipNumber,
    CloseReason? CloseReason,
    DateTimeOffset? ClosedAt,
    string? RemovalReason,
    DateTimeOffset? RemovedAt,
    string? AuthorEmail)
{
    public override string ToString() => "[redacted]";
}

/// <summary>Builds the views from rows and from the aggregate.</summary>
public static class ListingViews
{
    /// <summary>The view of a public row for a viewer who is not the author.</summary>
    public static ListingDetailsView ForPublic(PublicListingRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return From(row, isAuthor: false, authorOnly: null);
    }

    /// <summary>The view of a public row plus the author-only columns, for the author.</summary>
    public static ListingDetailsView ForAuthor(PublicListingRow row, AuthorOnlyRow authorOnly)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(authorOnly);

        return From(
            row,
            isAuthor: true,
            new AuthorOnlyView(
                authorOnly.ExactLatitude,
                authorOnly.ExactLongitude,
                authorOnly.ChipNumber,
                authorOnly.CloseReason,
                authorOnly.ClosedAt,
                authorOnly.RemovalReason,
                authorOnly.RemovedAt,
                authorOnly.Version,
                authorOnly.RadiusMetres,
                authorOnly.RetentionDueAt,
                authorOnly.RetentionNoticeAt));
    }

    /// <summary>The staff view: the public row plus the exact location, the chip number, the removal and the author's email.</summary>
    public static ListingDetailsView ForStaff(PublicListingRow row, AuthorOnlyRow details, string? authorEmail)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(details);

        return From(row, isAuthor: false, authorOnly: null) with
        {
            IsStaff = true,
            StaffOnly = new StaffOnlyView(
                details.ExactLatitude,
                details.ExactLongitude,
                details.RadiusMetres,
                details.ChipNumber,
                details.CloseReason,
                details.ClosedAt,
                details.RemovalReason,
                details.RemovedAt,
                authorEmail),
        };
    }

    /// <summary>The author's view of a listing that was just created (the aggregate, after its row version was read back).</summary>
    public static ListingDetailsView ForAuthor(Listing listing)
    {
        ArgumentNullException.ThrowIfNull(listing);

        return new ListingDetailsView(
            listing.Id,
            listing.Title,
            listing.Type,
            listing.Species,
            listing.Status,
            listing.AreaText,
            listing.PublicLocation.Latitude,
            listing.PublicLocation.Longitude,
            Radius.Create(listing.RadiusMetres).PublicMetres,
            listing.OccurredOn,
            listing.Description,
            listing.Breed,
            listing.Colour,
            listing.Size,
            listing.Collar,
            listing.ChipNumber is not null,
            listing.SightingOnly,
            [.. listing.Photos.OrderBy(photo => photo.Position).Select(photo => new PhotoRef(photo.Id, photo.Position))],
            listing.CreatedAt,
            listing.UpdatedAt,
            IsAuthor: true,
            new AuthorOnlyView(
                listing.Location.Latitude,
                listing.Location.Longitude,
                listing.ChipNumber,
                listing.CloseReason,
                listing.ClosedAt,
                listing.RemovalReason,
                listing.RemovedAt,
                listing.Version,
                listing.RadiusMetres,
                listing.RetentionDueAt,
                listing.RetentionNoticeAt),
            WhereNow: listing.WhereNow,
            WhereNowName: listing.WhereNowName);
    }

    private static ListingDetailsView From(PublicListingRow row, bool isAuthor, AuthorOnlyView? authorOnly) => new(
        row.Id,
        row.Title,
        row.Type,
        row.Species,
        row.Status,
        row.AreaText,
        row.PublicLatitude,
        row.PublicLongitude,
        Math.Max(row.RadiusMetres, (int)LocationFuzzer.CellMetres),
        row.OccurredOn,
        row.Description,
        row.Breed,
        row.Colour,
        row.Size,
        row.Collar,
        row.HasChip,
        row.SightingOnly,
        row.Photos,
        row.CreatedAt,
        row.UpdatedAt,
        isAuthor,
        authorOnly,
        WhereNow: row.WhereNow,
        WhereNowName: row.WhereNowName,
        Contactable: row.AuthorContactable);
}
