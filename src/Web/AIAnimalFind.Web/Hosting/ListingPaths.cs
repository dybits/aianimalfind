using System.Text.RegularExpressions;

namespace AIAnimalFind.Web.Hosting;

/// <summary>
/// The paths of the listing pages that need something more than the default: the upload gate (a large multipart body) and the Location
/// profile (geolocation and image previews). Exact paths only, any letter case, no sub-path and no trailing slash, so a look-alike
/// path never inherits the wider policy: <c>/listings/new</c> and <c>/listings/{guid}/edit</c> (the guid in its plain 8-4-4-4-12
/// form). The search page <c>/listings</c> is one of them.
/// </summary>
internal static partial class ListingPaths
{
    /// <summary>The page that publishes a listing.</summary>
    public const string NewListing = "/listings/new";

    /// <summary>The public search page (geolocation for "use my current location").</summary>
    public const string Search = "/listings";

    /// <summary>The pages that accept a large multipart upload: exactly these paths.</summary>
    internal static readonly IReadOnlySet<string> UploadPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        NewListing,
    };

    /// <summary>The pages that get the Location profile: exactly these paths.</summary>
    internal static readonly IReadOnlySet<string> LocationPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        NewListing,
        Search,
    };

    [GeneratedRegex(
        @"^/listings/[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}/edit\z",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        matchTimeoutMilliseconds: 100)]
    private static partial Regex EditPath();

    /// <summary>The path of the edit page of a listing.</summary>
    public static string Edit(Guid listingId) => $"/listings/{listingId:D}/edit";

    /// <summary>The path of the possible-matches section of a listing page.</summary>
    public static string Matches(Guid listingId) => $"/listings/{listingId:D}#possible-matches";

    /// <summary>True when the request path is a page that accepts an upload.</summary>
    public static bool IsUploadPath(PathString path) => path.HasValue && (UploadPaths.Contains(path.Value!) || IsEditPath(path.Value!));

    /// <summary>True for the two pages of the poster form (FEAT-039): exactly <c>/listings/new</c> and <c>/listings/{guid}/edit</c>, any letter case, no sub-path, no trailing slash.</summary>
    public static bool IsForm(PathString path) =>
        path.HasValue && (string.Equals(path.Value, NewListing, StringComparison.OrdinalIgnoreCase) || IsEditPath(path.Value!));

    /// <summary>True when the request path gets the Location profile.</summary>
    public static bool UsesLocationProfile(PathString path) => path.HasValue && (LocationPaths.Contains(path.Value!) || IsEditPath(path.Value!));

    /// <summary>True when the page shows a map and so loads Leaflet: the publish page, the edit page, the search page and the page of a listing (read-only map, FEAT-035). Which CSP and referrer policy each gets is decided by the middleware.</summary>
    public static bool UsesMap(PathString path) =>
        path.HasValue
        && (string.Equals(path.Value, NewListing, StringComparison.OrdinalIgnoreCase)
            || string.Equals(path.Value, Search, StringComparison.OrdinalIgnoreCase)
            || IsEditPath(path.Value!)
            || IsDetails(path));

    [GeneratedRegex(
        @"^/listings/[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}\z",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        matchTimeoutMilliseconds: 100)]
    private static partial Regex DetailsPath();

    /// <summary>
    /// True for the page of one listing: exactly <c>/listings/{guid}</c> (plain 8-4-4-4-12 form, any letter case), no sub-path, no trailing slash. It shows the
    /// read-only map of the public point (FEAT-035), so it loads Leaflet and gets the tile origin in its CSP - for a 200 answer only (see the middleware).
    /// </summary>
    public static bool IsDetails(PathString path) => path.HasValue && Matches(DetailsPath(), path.Value!);

    private static bool IsEditPath(string path) => Matches(EditPath(), path);

    private static bool Matches(Regex regex, string path)
    {
        try
        {
            return regex.IsMatch(path);
        }
        catch (RegexMatchTimeoutException)
        {
            return false;
        }
    }
}
