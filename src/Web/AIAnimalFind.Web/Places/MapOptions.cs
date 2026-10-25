using Microsoft.Extensions.Options;

namespace AIAnimalFind.Web.Places;

/// <summary>The map of the location picker (<c>Map</c> section, ADR-0019). Public configuration only.</summary>
internal sealed class MapOptions
{
    public const string SectionName = "Map";
    public const string EnabledKey = SectionName + ":Enabled";
    public const string TileUrlTemplateKey = SectionName + ":TileUrlTemplate";
    public const string DefaultLatitudeKey = SectionName + ":DefaultCenter:Latitude";
    public const string DefaultLongitudeKey = SectionName + ":DefaultCenter:Longitude";
    public const string DefaultZoomKey = SectionName + ":DefaultZoom";

    /// <summary>The standard OpenStreetMap tile server (the only one its tile policy allows without an agreement).</summary>
    public const string OpenStreetMapTiles = "https://tile.openstreetmap.org/{z}/{x}/{y}.png";

    /// <summary>Switches the map on. When off, the picker shows the coordinates fields only (the kill switch of the tile policy).</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>The tile address with <c>{z}</c>, <c>{x}</c> and <c>{y}</c>: https and one literal host (no <c>{s}</c> sub-domains).</summary>
    public string? TileUrlTemplate { get; set; } = OpenStreetMapTiles;

    /// <summary>Where the map starts when the form has no point yet (Vilnius).</summary>
    public MapCenter DefaultCenter { get; set; } = new();

    /// <summary>The zoom of that start view (1 to 18).</summary>
    public int DefaultZoom { get; set; } = 12;

    /// <summary>
    /// The origin (scheme and host, and port when not the default) of the tile address, for the <c>img-src</c> of the content security
    /// policy. Null when the template is not valid.
    /// </summary>
    public static string? TileOrigin(string? template) =>
        MapOptionsValidator.TryParseTemplate(template, out var uri) ? uri.GetLeftPart(UriPartial.Authority) : null;
}

/// <summary>A point on the map.</summary>
internal sealed class MapCenter
{
    /// <summary>Degrees north, -90 to 90.</summary>
    public double Latitude { get; set; } = 54.6872;

    /// <summary>Degrees east, -180 to 180.</summary>
    public double Longitude { get; set; } = 25.2797;
}

/// <summary>Validates <see cref="MapOptions"/>. Messages name only the configuration key, never its value.</summary>
internal sealed class MapOptionsValidator : IValidateOptions<MapOptions>
{
    public ValidateOptionsResult Validate(string? name, MapOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var failures = new List<string>();

        if (!TryParseTemplate(options.TileUrlTemplate, out _))
        {
            failures.Add($"{MapOptions.TileUrlTemplateKey} must be an absolute https URL with one literal host (no {{s}}), no credentials, query or fragment, and the placeholders {{z}}, {{x}} and {{y}}.");
        }

        if (!double.IsFinite(options.DefaultCenter.Latitude) || Math.Abs(options.DefaultCenter.Latitude) > 90)
        {
            failures.Add($"{MapOptions.DefaultLatitudeKey} must be between -90 and 90.");
        }

        if (!double.IsFinite(options.DefaultCenter.Longitude) || Math.Abs(options.DefaultCenter.Longitude) > 180)
        {
            failures.Add($"{MapOptions.DefaultLongitudeKey} must be between -180 and 180.");
        }

        if (options.DefaultZoom is < 1 or > 18)
        {
            failures.Add($"{MapOptions.DefaultZoomKey} must be between 1 and 18.");
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }

    /// <summary>True for an https template with the three placeholders and one literal host; <paramref name="uri"/> is then the template with sample numbers.</summary>
    internal static bool TryParseTemplate(string? template, out Uri uri)
    {
        uri = null!;
        if (string.IsNullOrWhiteSpace(template)
            || !template.Contains("{z}", StringComparison.Ordinal)
            || !template.Contains("{x}", StringComparison.Ordinal)
            || !template.Contains("{y}", StringComparison.Ordinal))
        {
            return false;
        }

        var sample = template.Replace("{z}", "1", StringComparison.Ordinal).Replace("{x}", "1", StringComparison.Ordinal).Replace("{y}", "1", StringComparison.Ordinal);
        if (sample.Any(c => c is '{' or '}' or <= ' ' or '"' or '\'' or '<' or '>' or '\\'))
        {
            return false;
        }

        if (!Uri.TryCreate(sample, UriKind.Absolute, out var parsed)
            || parsed.Scheme != Uri.UriSchemeHttps
            || !string.IsNullOrEmpty(parsed.UserInfo)
            || !string.IsNullOrEmpty(parsed.Fragment)
            || !string.IsNullOrEmpty(parsed.Query)
            || parsed.HostNameType != UriHostNameType.Dns)
        {
            return false;
        }

        uri = parsed;
        return true;
    }
}
