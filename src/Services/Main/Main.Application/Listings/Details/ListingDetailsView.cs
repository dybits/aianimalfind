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
    bool EmailShared,
    bool PhoneShared,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    bool IsAuthor,
    AuthorOnlyView? AuthorOnly);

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
    string? ContactPhone = null,
    int RadiusMetres = 0);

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
                authorOnly.ContactPhone,
                authorOnly.RadiusMetres));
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
            listing.ShowEmail,
            listing.ContactPhone is not null,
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
                listing.ContactPhone,
                listing.RadiusMetres));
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
        row.EmailShared,
        row.PhoneShared,
        row.CreatedAt,
        row.UpdatedAt,
        isAuthor,
        authorOnly);
}
