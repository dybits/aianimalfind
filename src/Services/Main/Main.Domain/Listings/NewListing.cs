namespace Main.Domain.Listings;

/// <summary>
/// The input of <see cref="Listing.Create"/>: what the author entered, already parsed. The ids are chosen by the caller because the
/// photo blobs are uploaded before the row is saved and their names contain the listing id and the photo ids.
/// </summary>
/// <param name="Id">The new listing id (sequential GUID).</param>
/// <param name="AuthorId">The token <c>sub</c> of the author.</param>
/// <param name="Type">Lost or Found.</param>
/// <param name="Species">The species.</param>
/// <param name="OccurredOn">The day the pet was lost or found.</param>
/// <param name="AreaText">The free-text area.</param>
/// <param name="Location">The exact point.</param>
/// <param name="RadiusMetres">The radius around the point in metres (50 to 10 000).</param>
/// <param name="Description">Free text, at most 2000 characters.</param>
/// <param name="Breed">The breed, at most 60 characters.</param>
/// <param name="Colour">Colour and markings, at most 100 characters.</param>
/// <param name="Size">The size class, if known.</param>
/// <param name="ChipNumber">The microchip number, if any.</param>
/// <param name="Collar">Whether a collar was worn.</param>
/// <param name="SightingOnly">Found only: the finder saw the animal but did not take it.</param>
/// <param name="Photos">The processed photos in gallery order.</param>
/// <param name="ShowEmail">The author shares the account email with signed-in users.</param>
/// <param name="ContactPhone">The phone number the author shares with signed-in users, or <see langword="null"/>.</param>
/// <param name="WhereNow">Found (not a sighting) only: where the animal is now.</param>
/// <param name="WhereNowName">The public name of the shelter or clinic (kinds Shelter and VetClinic only).</param>
public sealed record NewListing(
    Guid Id,
    Guid AuthorId,
    ListingType Type,
    Species Species,
    DateOnly OccurredOn,
    string AreaText,
    GeoPoint Location,
    int RadiusMetres,
    string? Description,
    string? Breed,
    string? Colour,
    AnimalSize? Size,
    string? ChipNumber,
    CollarInfo Collar,
    bool SightingOnly,
    IReadOnlyList<NewListingPhoto> Photos,
    bool ShowEmail = false,
    string? ContactPhone = null,
    WhereNowKind? WhereNow = null,
    string? WhereNowName = null);
