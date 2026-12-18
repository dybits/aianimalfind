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
    public const string WhereNowWithFinder = "WithFinder";
    public const string WhereNowShelter = "Shelter";
    public const string WhereNowVetClinic = "VetClinic";

    /// <summary>
    /// The fourth pill of "Where is the animal now?" (FEAT-039): "I only saw it". It is only a value of this form; <see cref="SightingOnly"/> turns it into the flag, and Main never sees it.
    /// </summary>
    public const string WhereNowSighting = "Sighting";

    public string? Type { get; set; }

    public string? Species { get; set; }

    /// <summary>The day as <c>yyyy-MM-dd</c>, which is what a date input submits.</summary>
    public string? OccurredOn { get; set; }

    public string? AreaText { get; set; }

    public string? Latitude { get; set; }

    public string? Longitude { get; set; }

    public string? RadiusMetres { get; set; } = DefaultRadius;

    private string? _description;

    /// <summary>
    /// The description with LF line breaks (FEAT-035, D4): a browser counts a line break as one character for <c>maxlength</c> but posts CRLF, so a text near the limit passed the form and was
    /// refused by Main. The setter turns <c>\r\n</c> into <c>\n</c> and then a lone <c>\r</c> into <c>\n</c> - not <c>ReplaceLineEndings</c>, which would also swallow characters the unsafe-character
    /// check must refuse. It covers binding, validation, the values sent to Main and the edit form that is filled from a stored (maybe CRLF) text.
    /// </summary>
    public string? Description
    {
        get => _description;
        set => _description = value?.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
    }

    public string? Breed { get; set; }

    public string? Colour { get; set; }

    public string? Size { get; set; }

    public string? ChipNumber { get; set; }

    public string? Collar { get; set; } = DefaultCollar;

    private bool _sightingOnly;

    /// <summary>
    /// True when the animal was only seen: the old checkbox was posted (<c>Input.SightingOnly</c>, a page opened before FEAT-039) or the pill <see cref="WhereNowSighting"/> was chosen. It is a getter over
    /// both, so the order in which the form is bound does not matter; the validator and the fields sent to Main ask this first, so Main gets <c>sightingOnly=true</c> and no <c>whereNow</c>.
    /// </summary>
    public bool SightingOnly
    {
        get => _sightingOnly || string.Equals(WhereNow?.Trim(), WhereNowSighting, StringComparison.Ordinal);
        set => _sightingOnly = value;
    }

    /// <summary>Found, not a sighting: <c>WithFinder</c>, <c>Shelter</c> or <c>VetClinic</c> (US-4). The pill "I only saw it" posts <c>Sighting</c> here (see <see cref="SightingOnly"/>).</summary>
    public string? WhereNow { get; set; }

    /// <summary>The public name of the shelter or clinic (Shelter and VetClinic only). Not the finder's address.</summary>
    public string? WhereNowName { get; set; }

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
    /// The multipart text fields Main reads, by their exact names. Empty values are left out; the sighting flag is sent only for a Found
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

        AddWhereNow(fields, IsFound);

        return fields;
    }

    /// <summary>
    /// The fields of an edit: those of <see cref="ToFields"/> without type and species (a listing keeps both) and with the row version.
    /// The sighting flag follows the type of the stored listing, which the caller passes in <paramref name="isFound"/>.
    /// </summary>
    public IReadOnlyDictionary<string, string> ToEditFields(bool isFound)
    {
        var fields = new Dictionary<string, string>(ToFields(), StringComparer.Ordinal);
        fields.Remove("type");
        fields.Remove("species");
        fields.Remove("sightingOnly");
        fields.Remove("whereNow");
        fields.Remove("whereNowName");
        Add(fields, "version", Version);
        AddWhereNow(fields, isFound);
        if (isFound && SightingOnly)
        {
            fields["sightingOnly"] = "true";
        }

        return fields;
    }

    /// <summary>
    /// Where-now is sent only for a Found listing that is not a sighting; a Lost listing and a sighting never carry it (Main refuses it).
    /// The name goes with a shelter or a clinic only.
    /// </summary>
    private void AddWhereNow(Dictionary<string, string> fields, bool isFound)
    {
        if (!isFound || SightingOnly)
        {
            return;
        }

        Add(fields, "whereNow", WhereNow);
        if (WhereNow is WhereNowShelter or WhereNowVetClinic)
        {
            Add(fields, "whereNowName", WhereNowName);
        }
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
