using Main.Domain.Listings;

namespace Main.Application.Listings.Create;

/// <summary>
/// One uploaded file, not yet read. The length is the announced size of the upload (checked against the limit before anything is
/// decoded); <see cref="Open"/> gives a fresh stream, which the handler disposes. The original file name is deliberately absent: it
/// reaches no log, no DTO and no storage path.
/// </summary>
/// <param name="Length">The size of the upload in bytes.</param>
/// <param name="Open">Opens the content for reading.</param>
public sealed record PhotoUpload(long Length, Func<Stream> Open);

/// <summary>
/// <c>POST /api/listings</c>: what the signed-in author entered (US-1). The user id and email come from the access token, never from
/// the form.
/// </summary>
/// <param name="UserId">The token <c>sub</c>.</param>
/// <param name="Email">The token <c>email</c> claim (the author snapshot, ADR-0012). Personal data: never logged.</param>
/// <param name="Type">Lost or Found.</param>
/// <param name="Species">The species.</param>
/// <param name="OccurredOn">The day the pet was lost or found.</param>
/// <param name="AreaText">The free-text area (3 to 100 characters).</param>
/// <param name="Latitude">The exact latitude.</param>
/// <param name="Longitude">The exact longitude.</param>
/// <param name="RadiusMetres">The radius in metres (50 to 10 000).</param>
/// <param name="Description">Free text, at most 2000 characters.</param>
/// <param name="Breed">The breed, at most 60 characters.</param>
/// <param name="Colour">Colour and markings, at most 100 characters.</param>
/// <param name="Size">The size class.</param>
/// <param name="ChipNumber">The microchip number (letters and digits, at most 23).</param>
/// <param name="Collar">Whether a collar was worn.</param>
/// <param name="SightingOnly">Found only: the finder saw the animal but did not take it.</param>
/// <param name="Photos">The uploaded files (0 to 5).</param>
/// <param name="ShowEmail">Share the account email with signed-in users.</param>
/// <param name="ShowPhone">Share <paramref name="Phone"/> with signed-in users.</param>
/// <param name="Phone">The phone number (7 to 15 digits, optional +); required when <paramref name="ShowPhone"/> is set and ignored otherwise. Personal data: never logged.</param>
/// <param name="WhereNow">Found (not a sighting) only: where the animal is now; refused for Lost and for a sighting.</param>
/// <param name="WhereNowName">The public name of the shelter or clinic (kinds Shelter and VetClinic); dropped for WithFinder.</param>
public sealed record CreateListingCommand(
    Guid UserId,
    string Email,
    ListingType Type,
    Species Species,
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
    IReadOnlyList<PhotoUpload> Photos,
    bool ShowEmail = false,
    bool ShowPhone = false,
    string? Phone = null,
    WhereNowKind? WhereNow = null,
    string? WhereNowName = null);
