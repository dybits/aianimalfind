namespace AIAnimalFind.Web.Hosting;

/// <summary>
/// The paths of the listing pages that need something more than the default: the upload gate (a large multipart body) and the Location
/// profile (geolocation and image previews). Exact paths only, any letter case, no sub-path and no trailing slash, so a look-alike
/// path never inherits the wider policy. Later PRs add <c>/listings/{guid}/edit</c> and <c>/listings</c> here.
/// </summary>
internal static class ListingPaths
{
    /// <summary>The page that publishes a listing.</summary>
    public const string NewListing = "/listings/new";

    /// <summary>The pages that accept a large multipart upload: exactly these paths.</summary>
    internal static readonly IReadOnlySet<string> UploadPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        NewListing,
    };

    /// <summary>The pages that get the Location profile: exactly these paths.</summary>
    internal static readonly IReadOnlySet<string> LocationPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        NewListing,
    };

    /// <summary>True when the request path is a page that accepts an upload.</summary>
    public static bool IsUploadPath(PathString path) => path.HasValue && UploadPaths.Contains(path.Value!);

    /// <summary>True when the request path gets the Location profile.</summary>
    public static bool UsesLocationProfile(PathString path) => path.HasValue && LocationPaths.Contains(path.Value!);
}
