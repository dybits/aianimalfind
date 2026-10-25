namespace AIAnimalFind.Web.Main;

/// <summary>
/// The bound fields of the new-listing form (form names <c>Input.Type</c>, <c>Input.Species</c>, ...). Everything is text on purpose: a
/// person's input comes back exactly as typed after a refusal (the files cannot come back, a browser cannot refill a file input), and
/// a bad number or date is a field message instead of a binding failure.
/// </summary>
public sealed class ListingFormInput
{
    public const string TypeLost = "Lost";
    public const string TypeFound = "Found";
    public const string DefaultRadius = "500";
    public const string DefaultCollar = "Unknown";

    public string? Type { get; set; }

    public string? Species { get; set; }

    /// <summary>The day as <c>yyyy-MM-dd</c>, which is what a date input submits.</summary>
    public string? OccurredOn { get; set; }

    public string? AreaText { get; set; }

    public string? Latitude { get; set; }

    public string? Longitude { get; set; }

    public string? RadiusMetres { get; set; } = DefaultRadius;

    public string? Description { get; set; }

    public string? Breed { get; set; }

    public string? Colour { get; set; }

    public string? Size { get; set; }

    public string? ChipNumber { get; set; }

    public string? Collar { get; set; } = DefaultCollar;

    public bool SightingOnly { get; set; }

    /// <summary>Share the account email with signed-in users (US-2). Off by default.</summary>
    public bool ShowEmail { get; set; }

    /// <summary>Share <see cref="Phone"/> with signed-in users (US-2). Off by default.</summary>
    public bool ShowPhone { get; set; }

    /// <summary>The phone number to share; only sent while <see cref="ShowPhone"/> is set. Personal data: never logged.</summary>
    public string? Phone { get; set; }

    /// <summary>
    /// The address search without JavaScript (ADR-0019): <c>search</c> or <c>use</c>, set by the button that was pressed. Never sent to Main.
    /// </summary>
    public string? PlaceAction { get; set; }

    /// <summary>The text of the address search box. Personal data: never logged, never sent to Main.</summary>
    public string? PlaceQuery { get; set; }

    /// <summary>The suggestion chosen without JavaScript, as <c>latitude;longitude;shortName</c>. Never sent to Main.</summary>
    public string? PlaceChoice { get; set; }

    /// <summary>The row version the edit form was loaded with (base64), round-tripped as a hidden field.</summary>
    public string? Version { get; set; }

    public bool IsFound => string.Equals(Type, TypeFound, StringComparison.Ordinal);

    /// <summary>
    /// The multipart text fields Main reads, by their exact names. Empty values are left out; "sighting only" is sent only for a Found
    /// listing (the checkbox does not exist for a Lost one).
    /// </summary>
    public IReadOnlyDictionary<string, string> ToFields()
    {
        var fields = new Dictionary<string, string>(StringComparer.Ordinal);
        Add(fields, "type", Type);
        Add(fields, "species", Species);
        Add(fields, "occurredOn", OccurredOn);
        Add(fields, "areaText", AreaText);
        Add(fields, "latitude", Latitude);
        Add(fields, "longitude", Longitude);
        Add(fields, "radiusMetres", RadiusMetres);
        Add(fields, "description", Description);
        Add(fields, "breed", Breed);
        Add(fields, "colour", Colour);
        Add(fields, "size", Size);
        Add(fields, "chipNumber", ChipNumber);
        Add(fields, "collar", Collar);
        if (IsFound && SightingOnly)
        {
            fields["sightingOnly"] = "true";
        }

        if (ShowEmail)
        {
            fields["showEmail"] = "true";
        }

        if (ShowPhone)
        {
            fields["showPhone"] = "true";
            Add(fields, "phone", Phone);
        }

        return fields;
    }

    /// <summary>
    /// The fields of an edit: those of <see cref="ToFields"/> without type and species (a listing keeps both) and with the row version.
    /// "Sighting only" follows the type of the stored listing, which the caller passes in <paramref name="isFound"/>.
    /// </summary>
    public IReadOnlyDictionary<string, string> ToEditFields(bool isFound)
    {
        var fields = new Dictionary<string, string>(ToFields(), StringComparer.Ordinal);
        fields.Remove("type");
        fields.Remove("species");
        fields.Remove("sightingOnly");
        Add(fields, "version", Version);
        if (isFound && SightingOnly)
        {
            fields["sightingOnly"] = "true";
        }

        return fields;
    }

    private static void Add(Dictionary<string, string> fields, string name, string? value)
    {
        var trimmed = value?.Trim();
        if (!string.IsNullOrEmpty(trimmed))
        {
            fields[name] = trimmed;
        }
    }
}
