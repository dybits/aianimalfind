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
    public const string AreaTextLength = "areaText.length";
    public const string DescriptionTooLong = "description.too-long";
    public const string BreedTooLong = "breed.too-long";
    public const string ColourTooLong = "colour.too-long";
    public const string PhotosTooMany = "photos.too-many";
    public const string PhotosFoundNeedsOne = "photos.found-needs-one";
    public const string SightingOnlyNotFound = "sightingOnly.not-found";
}
