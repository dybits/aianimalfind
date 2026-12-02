using System.Text.Json.Serialization;
using Main.Domain.Listings;

namespace Main.Api.Features.Listings;

/// <summary>
/// A listing as the caller may see it. The public shape (every visitor and every signed-in user who is not the author) has no member
/// of the author-only group: those members are absent from the JSON, not null. Never contains the author id or account email, the
/// exact location (except for the author), a chip number (except for the author) or any contact detail.
/// </summary>
/// <param name="Id">The listing id.</param>
/// <param name="Title">The generated title, for example "Found cat - Antakalnis".</param>
/// <param name="Type">Lost or Found.</param>
/// <param name="Species">Dog, Cat, Bird or Other.</param>
/// <param name="Status">Active, Closed or Removed. A visitor only ever sees Active.</param>
/// <param name="AreaText">The free-text area the author entered.</param>
/// <param name="ApproximateLocation">The grid-snapped point (about 300 m) and a radius of at least 300 m.</param>
/// <param name="OccurredOn">The day the pet was lost or found.</param>
/// <param name="Description">The author's description (may be empty).</param>
/// <param name="Breed">The breed, when given.</param>
/// <param name="Colour">Colour and markings, when given.</param>
/// <param name="Size">Small, Medium or Large, when given.</param>
/// <param name="Collar">Yes, No or Unknown.</param>
/// <param name="HasChip">Whether a microchip number was given. The number itself is shown to the author only.</param>
/// <param name="SightingOnly">Found only: the finder saw the animal but did not take it.</param>
/// <param name="WhereNow">Found (not a sighting) only: where the animal is now. Absent for Lost listings and sightings.</param>
/// <param name="Photos">The gallery in order; fetch a photo with the photo endpoint.</param>
/// <param name="CreatedAt">When the listing was created (UTC).</param>
/// <param name="UpdatedAt">When the listing was last changed (UTC).</param>
/// <param name="Viewer">Who is looking.</param>
/// <param name="ExactLocation">Author only: the exact point.</param>
/// <param name="ChipNumber">Author only: the microchip number.</param>
/// <param name="CloseReason">Author only: why the listing was closed.</param>
/// <param name="ClosedAt">Author only: when the listing was closed.</param>
/// <param name="Removal">Author only: the moderator's reason, when the listing was removed.</param>
/// <param name="Version">Author only: the row version (base64) that an edit sends back.</param>
/// <param name="AuthorEmail">Staff only: the author's account email. Personal data.</param>
/// <param name="Contactable">False when nobody can ask the author for contact (the author's account is erased); the page then shows no contact button. True does not promise the listing accepts requests: <c>GET /api/listings/{id}/contact-eligibility</c> says that.</param>
/// <param name="Retention">Author only, only while the listing is Closed and has a deletion date (FEAT-028): when the listing is deleted automatically and whether the warning e-mail was sent. Absent for everyone else, for Active and Removed listings.</param>
/// <param name="ChipMatchFound">Create and edit only (always present there): true when the saved chip number matches a live listing of the opposite type by another author. One shape for every outcome: false for no chip, a short chip, no match or a failed lookup. Absent in every other response.</param>
internal sealed record ListingDetailsResponse(
    Guid Id,
    string Title,
    ListingType Type,
    Species Species,
    ListingStatus Status,
    string AreaText,
    ApproximateLocationResponse ApproximateLocation,
    DateOnly OccurredOn,
    string Description,
    string? Breed,
    string? Colour,
    AnimalSize? Size,
    CollarInfo Collar,
    bool HasChip,
    bool SightingOnly,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] WhereNowResponse? WhereNow,
    IReadOnlyList<PhotoResponse> Photos,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    ViewerResponse Viewer,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ExactLocationResponse? ExactLocation = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ChipNumber = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] CloseReason? CloseReason = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateTimeOffset? ClosedAt = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] RemovalResponse? Removal = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Version = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? AuthorEmail = null,
    bool Contactable = true,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? ChipMatchFound = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] RetentionResponse? Retention = null);

/// <summary>When a Closed listing is deleted automatically (FEAT-028, US-2). Author only.</summary>
/// <param name="DeleteOn">The day (UTC) the listing is deleted at the earliest; after the warning e-mail it is at least seven days after the e-mail.</param>
/// <param name="NoticeSent">True once the warning e-mail was sent (or could not be sent): the page then also says how to keep the listing.</param>
internal sealed record RetentionResponse(DateOnly DeleteOn, bool NoticeSent)
{
    /// <summary>The block of a listing, or <see langword="null"/> unless it is Closed and has a date.</summary>
    public static RetentionResponse? Of(ListingStatus status, DateTimeOffset? dueAt, DateTimeOffset? noticeAt) =>
        status == ListingStatus.Closed && dueAt is { } due ? new RetentionResponse(DateOnly.FromDateTime(due.UtcDateTime), noticeAt is not null) : null;
}

/// <summary>Where a found animal is now. The name is the public name of the shelter or clinic; with the finder it is absent (the finder's name and address are never stored).</summary>
/// <param name="Kind">WithFinder, Shelter or VetClinic.</param>
/// <param name="Name">The shelter or clinic name (Shelter and VetClinic only).</param>
internal sealed record WhereNowResponse(WhereNowKind Kind, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Name);

/// <summary>The public point of a listing: the centre of a ~300 m grid cell, never the exact point.</summary>
/// <param name="Latitude">Degrees north.</param>
/// <param name="Longitude">Degrees east.</param>
/// <param name="RadiusMetres">The radius shown to the public (the author's radius, at least 300 m).</param>
internal sealed record ApproximateLocationResponse(double Latitude, double Longitude, int RadiusMetres);

/// <summary>The exact point of a listing. Only the author gets it.</summary>
/// <param name="Latitude">Degrees north.</param>
/// <param name="Longitude">Degrees east.</param>
/// <param name="RadiusMetres">The radius the author entered (the public shape shows at least 300 m); the edit form needs it.</param>
internal sealed record ExactLocationResponse(double Latitude, double Longitude, int RadiusMetres);

/// <summary>One photo of the gallery.</summary>
/// <param name="Id">The photo id, for the photo endpoint.</param>
/// <param name="Position">The 0-based position in the gallery.</param>
internal sealed record PhotoResponse(Guid Id, int Position);

/// <summary>Who is looking at the listing.</summary>
/// <param name="IsAuthor">The caller is the author.</param>
/// <param name="IsStaff">The caller is a Moderator or Admin whom Auth confirmed for this request (then the exact location, the chip number, the removal and the author's email are included).</param>
internal sealed record ViewerResponse(bool IsAuthor, bool IsStaff);

/// <summary>The reason a moderator removed the listing.</summary>
/// <param name="Reason">The reason the moderator gave.</param>
/// <param name="RemovedAt">When the listing was removed (UTC).</param>
internal sealed record RemovalResponse(string Reason, DateTimeOffset? RemovedAt);
