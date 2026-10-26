using Main.Application.Listings.Create;
using Main.Domain.Listings;

namespace Main.Application.Listings.Edit;

/// <summary>
/// <c>PUT /api/listings/{id}</c>: the whole edit form of the author (US-3). The user id and email come from the access token, never
/// from the form. Type and species are not part of it: they cannot change after publishing.
/// </summary>
/// <param name="UserId">The token <c>sub</c>; must be the author, otherwise the answer is 404.</param>
/// <param name="Email">The token <c>email</c> claim (refreshes the author snapshot). Personal data: never logged.</param>
/// <param name="ListingId">The listing from the route.</param>
/// <param name="Version">The row version the edit form was loaded with; a different one means the listing was changed elsewhere.</param>
/// <param name="OccurredOn">The day the pet was lost or found.</param>
/// <param name="AreaText">The free-text area.</param>
/// <param name="Latitude">The exact latitude.</param>
/// <param name="Longitude">The exact longitude.</param>
/// <param name="RadiusMetres">The radius in metres (50 to 10 000).</param>
/// <param name="Description">Free text.</param>
/// <param name="Breed">The breed.</param>
/// <param name="Colour">Colour and markings.</param>
/// <param name="Size">The size class.</param>
/// <param name="ChipNumber">The microchip number.</param>
/// <param name="Collar">Whether a collar was worn.</param>
/// <param name="SightingOnly">Found only.</param>
/// <param name="ShowEmail">Share the account email with signed-in users.</param>
/// <param name="ShowPhone">Share <paramref name="Phone"/> with signed-in users.</param>
/// <param name="Phone">The phone number; required when <paramref name="ShowPhone"/> is set and ignored otherwise. Personal data: never logged.</param>
/// <param name="WhereNow">Found (not a sighting) only: where the animal is now; switching the sighting flag on clears it.</param>
/// <param name="WhereNowName">The public name of the shelter or clinic (kinds Shelter and VetClinic); dropped for WithFinder.</param>
/// <param name="RemovePhotoIds">The photos to remove.</param>
/// <param name="NewPhotos">The files to add.</param>
public sealed record EditListingCommand(
    Guid UserId,
    string Email,
    Guid ListingId,
    byte[] Version,
    DateOnly OccurredOn,
    string AreaText,
    double Latitude,
    double Longitude,
    int RadiusMetres,
    string? Description,
    string? Breed,
    string? Colour,
    AnimalSize? Size,
    string? ChipNumber,
    CollarInfo Collar,
    bool SightingOnly,
    bool ShowEmail,
    bool ShowPhone,
    string? Phone,
    IReadOnlyList<Guid> RemovePhotoIds,
    IReadOnlyList<PhotoUpload> NewPhotos,
    WhereNowKind? WhereNow = null,
    string? WhereNowName = null);
