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
        @"^/listings/[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}/edit$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        matchTimeoutMilliseconds: 100)]
    private static partial Regex EditPath();

    /// <summary>The path of the edit page of a listing.</summary>
    public static string Edit(Guid listingId) => $"/listings/{listingId:D}/edit";

    /// <summary>True when the request path is a page that accepts an upload.</summary>
    public static bool IsUploadPath(PathString path) => path.HasValue && (UploadPaths.Contains(path.Value!) || IsEditPath(path.Value!));

    /// <summary>True when the request path gets the Location profile.</summary>
    public static bool UsesLocationProfile(PathString path) => path.HasValue && (LocationPaths.Contains(path.Value!) || IsEditPath(path.Value!));

    /// <summary>True when the page shows the map picker and so loads Leaflet and gets the tile origin and the referrer policy: the publish page, the edit page and the search page.</summary>
    public static bool UsesMap(PathString path) =>
        path.HasValue
        && (string.Equals(path.Value, NewListing, StringComparison.OrdinalIgnoreCase)
            || string.Equals(path.Value, Search, StringComparison.OrdinalIgnoreCase)
            || IsEditPath(path.Value!));

    private static bool IsEditPath(string path)
    {
        try
        {
            return EditPath().IsMatch(path);
        }
        catch (RegexMatchTimeoutException)
        {
            return false;
        }
    }
}
