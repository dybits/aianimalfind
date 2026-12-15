namespace AIAnimalFind.Web.Hosting;

/// <summary>The Content-Security-Policy values (design section 7.3): the default profile, and the Google profile of the two pages that show the Google button.</summary>
internal static class CspProfiles
{
    /// <summary>
    /// Scripts and styles only from this origin, so an inline script or a style attribute is blocked: markup must use files under
    /// <c>wwwroot</c> and <c>data-</c> attributes. No framing, no plug-ins, no base tag, forms only to this origin.
    /// </summary>
    public const string Default =
        "default-src 'self'; " +
        "script-src 'self'; " +
        "style-src 'self'; " +
        "img-src 'self' data:; " +
        "font-src 'self'; " +
        "connect-src 'self'; " +
        "frame-src 'none'; " +
        "object-src 'none'; " +
        "base-uri 'none'; " +
        "form-action 'self'; " +
        "frame-ancestors 'none'";

    /// <summary>
    /// The default profile plus exactly what Google Identity Services needs (the profile proven on Auth's Google test page): its
    /// script, its frames and connections under <c>/gsi/</c> and its button stylesheet. Still no inline script, no <c>eval</c>.
    /// </summary>
    public const string Google =
        "default-src 'self'; " +
        "script-src 'self' https://accounts.google.com/gsi/client; " +
        "style-src 'self' https://accounts.google.com/gsi/style; " +
        "img-src 'self' data:; " +
        "font-src 'self'; " +
        "connect-src 'self' https://accounts.google.com/gsi/; " +
        "frame-src https://accounts.google.com/gsi/; " +
        "object-src 'none'; " +
        "base-uri 'none'; " +
        "form-action 'self'; " +
        "frame-ancestors 'none'";

    /// <summary>
    /// The Location profile of the listing form (ADR-0014): the default profile plus <c>blob:</c> images, so the photos a person has just
    /// chosen can be previewed locally. Still no inline script, no <c>eval</c>, no other origin. The pages with the map add the tile origin
    /// (<see cref="LocationWithTiles"/>, ADR-0019).
    /// </summary>
    public const string Location =
        "default-src 'self'; " +
        "script-src 'self'; " +
        "style-src 'self'; " +
        "img-src 'self' data: blob:; " +
        "font-src 'self'; " +
        "connect-src 'self'; " +
        "frame-src 'none'; " +
        "object-src 'none'; " +
        "base-uri 'none'; " +
        "form-action 'self'; " +
        "frame-ancestors 'none'";

    /// <summary>
    /// The Location profile for the pages with the map (ADR-0019): <see cref="Location"/> plus the one origin the map tiles come from in
    /// <c>img-src</c>. Nothing else changes: no new <c>script-src</c>, <c>style-src</c> or <c>connect-src</c> origin. Without a tile origin
    /// (the map is switched off) it is exactly <see cref="Location"/>.
    /// </summary>
    /// <param name="tileOrigin">The scheme and host of the tile server, from <c>MapOptions.TileOrigin</c>; already validated as https.</param>
    public static string LocationWithTiles(string? tileOrigin) =>
        string.IsNullOrEmpty(tileOrigin) ? Location : Location.Replace("img-src 'self' data: blob:;", $"img-src 'self' data: blob: {tileOrigin};", StringComparison.Ordinal);

    /// <summary>
    /// The default profile plus the tile origin in <c>img-src</c>, for the page of a listing (FEAT-035, ADR-0019 amendment): that page shows a read-only map but needs
    /// neither <c>blob:</c> images nor the position, so it does not get <see cref="LocationWithTiles"/>. Nothing else changes: no new script, style or connect origin.
    /// Without a tile origin it is exactly <see cref="Default"/>.
    /// </summary>
    /// <param name="tileOrigin">The scheme and host of the tile server, from <c>MapOptions.TileOrigin</c>; already validated as https.</param>
    public static string DefaultWithTiles(string? tileOrigin) =>
        string.IsNullOrEmpty(tileOrigin) ? Default : Default.Replace("img-src 'self' data:;", $"img-src 'self' data: {tileOrigin};", StringComparison.Ordinal);

    /// <summary>
    /// The Referrer-Policy of the pages with the map (ADR-0019): the tile policy requires a Referer, and this sends the site origin only,
    /// never a path with a listing id, to another site.
    /// </summary>
    public const string LocationReferrerPolicy = "strict-origin-when-cross-origin";

    /// <summary>
    /// The Permissions-Policy of the Location profile: this origin may ask for the position (the "use my current location" button).
    /// The camera and the microphone stay off: the file picker of a phone needs no camera permission.
    /// </summary>
    public const string LocationPermissionsPolicy = "camera=(), microphone=(), geolocation=(self)";

    /// <summary>Google needs to see the origin of the page to accept it (Authorised JavaScript origins).</summary>
    public const string GoogleReferrerPolicy = "strict-origin-when-cross-origin";

    /// <summary>The Google sign-in popup must be able to talk back to the page that opened it.</summary>
    public const string GoogleOpenerPolicy = "same-origin-allow-popups";

    /// <summary>
    /// The pages that show the Google button and so get the Google profile (BR-6, BR-10): exactly these paths, any letter case,
    /// no sub-path and no trailing slash. Adding a page with the button (planned account page) is one line here.
    /// </summary>
    internal static readonly IReadOnlySet<string> GooglePaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "/login",
        "/register",
    };

    /// <summary>True for the page that e-mail verification links open (<c>/verify-email</c> and its POST): the Referer must be empty there.</summary>
    internal static bool UsesNoReferrerProfile(PathString path) =>
        path.StartsWithSegments(Auth.VerificationPaths.VerifyPath, StringComparison.OrdinalIgnoreCase);

    /// <summary>True when the Google profile applies to the request path.</summary>
    internal static bool UsesGoogleProfile(PathString path) => path.HasValue && GooglePaths.Contains(path.Value!);
}
