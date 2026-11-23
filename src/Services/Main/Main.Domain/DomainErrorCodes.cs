namespace Main.Domain;

/// <summary>
/// The stable codes of domain rule violations. They are the validation codes of the API (<c>errors{field:[code]}</c>, design
/// section 3.3); the Web client maps each code to its own English text and never renders anything else from Main.
/// </summary>
public static class DomainErrorCodes
{
    public const string LatitudeOutOfRange = "latitude.out-of-range";
    public const string LongitudeOutOfRange = "longitude.out-of-range";
    public const string LatitudePrecision = "latitude.precision";
    public const string LongitudePrecision = "longitude.precision";
    public const string RadiusOutOfRange = "radius.out-of-range";
    public const string ChipNumberInvalid = "chipNumber.invalid";
    public const string ChipNumberCharacters = "chipNumber.characters";
    public const string AreaTextLength = "areaText.length";
    public const string DescriptionTooLong = "description.too-long";
    public const string BreedTooLong = "breed.too-long";
    public const string ColourTooLong = "colour.too-long";
    public const string PhotosTooMany = "photos.too-many";
    public const string PhotosFoundNeedsOne = "photos.found-needs-one";
    public const string SightingOnlyNotFound = "sightingOnly.not-found";
    public const string VersionInvalid = "version.invalid";
    public const string RemovePhotoIdsInvalid = "removePhotoIds.invalid";
    public const string CommentInvalid = "comment.invalid";
    public const string ReasonInvalid = "reason.invalid";
    public const string ReasonRequired = "reason.required";
    public const string ReasonTooLong = "reason.too-long";
    public const string CommentTooLong = "comment.too-long";
    public const string AreaTextUnsafe = "areaText.unsafe-characters";
    public const string DescriptionUnsafe = "description.unsafe-characters";
    public const string BreedUnsafe = "breed.unsafe-characters";
    public const string ColourUnsafe = "colour.unsafe-characters";
    public const string WhereNowRequired = "whereNow.required";
    public const string WhereNowInvalid = "whereNow.invalid";
    public const string WhereNowNotAllowed = "whereNow.not-allowed";
    public const string WhereNowNameRequired = "whereNowName.required";
    public const string WhereNowNameLength = "whereNowName.length";
    public const string WhereNowNameUnsafe = "whereNowName.unsafe-characters";

    // Contact requests (FEAT-011, HTTP 400 field codes).
    public const string ConsentRequired = "consent.required";
    public const string ConsentVersionUnknown = "consentVersion.unknown";
    public const string AttachmentsRequired = "attachments.required";
    public const string AttachmentsTooMany = "attachments.too-many";
    public const string AttachmentsDuplicate = "attachments.duplicate";

    /// <summary>The stable code of a write refused because the account was erased (HTTP 401, FEAT-010).</summary>
    public const string AccountDeleted = "account-deleted";

    // State conflicts (HTTP 409): the listing is not in a state that allows the change.
    public const string ListingNotEditable = "listing-not-editable";
    public const string ListingNotActive = "listing-not-active";
    public const string ListingNotClosed = "listing-not-closed";
    public const string ListingModified = "listing-modified";
    public const string ListingNotRemovable = "listing-not-removable";
    public const string ListingNotRemoved = "listing-not-removed";

    /// <summary>True for the codes that mean "the state of the listing does not allow this" (a 409), not "the input is wrong" (a 400).</summary>
    public static bool IsStateConflict(string code) =>
        code is ListingNotEditable or ListingNotActive or ListingNotClosed or ListingModified or ListingNotRemovable or ListingNotRemoved;
}
