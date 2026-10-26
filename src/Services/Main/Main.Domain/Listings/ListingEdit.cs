namespace Main.Domain.Listings;

/// <summary>
/// The input of <see cref="Listing.Edit"/>: every editable field as the author sent it (the whole form, not a patch), the photos to
/// remove and the already processed new photos. Type and species are not here: they cannot change after publishing.
/// </summary>
/// <param name="OccurredOn">The day the pet was lost or found.</param>
/// <param name="AreaText">The free-text area.</param>
/// <param name="Location">The exact point.</param>
/// <param name="RadiusMetres">The radius in metres (50 to 10 000).</param>
/// <param name="Description">Free text, at most 2000 characters.</param>
/// <param name="Breed">The breed.</param>
/// <param name="Colour">Colour and markings.</param>
/// <param name="Size">The size class, if known.</param>
/// <param name="ChipNumber">The microchip number, if any.</param>
/// <param name="Collar">Whether a collar was worn.</param>
/// <param name="SightingOnly">Found only.</param>
/// <param name="ShowEmail">Share the account email with signed-in users.</param>
/// <param name="ContactPhone">The phone number to share, or <see langword="null"/> to share none (withdrawing consent erases it).</param>
/// <param name="WhereNow">Found (not a sighting) only: where the animal is now.</param>
/// <param name="WhereNowName">The public name of the shelter or clinic (kinds Shelter and VetClinic only).</param>
/// <param name="RemovePhotoIds">The ids of the photos to remove.</param>
/// <param name="NewPhotos">The new photos, appended after the kept ones.</param>
public sealed record ListingEdit(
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
    bool ShowEmail,
    string? ContactPhone,
    IReadOnlyCollection<Guid> RemovePhotoIds,
    IReadOnlyList<NewListingPhoto> NewPhotos,
    WhereNowKind? WhereNow = null,
    string? WhereNowName = null);
