using AIAnimalFind.Web.Places;
using Microsoft.Extensions.Options;

namespace AIAnimalFind.Web.Hosting;

/// <summary>
/// Adds the security headers of design section 7.3 to every response. They are applied when the response starts, so they are also
/// on the answers of the exception handler, the status code pages, redirects and static assets.
/// </summary>
internal sealed class SecurityHeadersMiddleware(RequestDelegate next, IHostEnvironment environment, IOptions<GoogleOptions> google, IOptions<MapOptions>? map = null)
{
    internal const string StrictTransportSecurity = "max-age=31536000; includeSubDomains";
    internal const string PermissionsPolicy = "camera=(), microphone=(), geolocation=()";

    /// <summary>The origin the map tiles come from, or null when the map is switched off (then the pages with the map keep the plain Location profile).</summary>
    private readonly string? _tileOrigin = TileOriginOf(map?.Value ?? new MapOptions());

    public Task InvokeAsync(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var sendHsts = !environment.IsDevelopment();
        var googleEnabled = google.Value.Enabled;
        context.Response.OnStarting(static state =>
        {
            var (httpContext, hsts, googleOn, tileOrigin) = ((HttpContext, bool, bool, string?))state;
            Apply(httpContext, hsts, googleOn, tileOrigin);
            return Task.CompletedTask;
        }, (context, sendHsts, googleEnabled, _tileOrigin));

        return next(context);
    }

    private static void Apply(HttpContext context, bool sendHsts, bool googleEnabled, string? tileOrigin)
    {
        var headers = context.Response.Headers;
        headers.XContentTypeOptions = "nosniff";
        headers.XFrameOptions = "DENY";
        headers["Permissions-Policy"] = PermissionsPolicy;

        // The path is read when the response starts, so a re-executed error page gets the default profile, never the Google or the
        // Location one.
        if (googleEnabled && CspProfiles.UsesGoogleProfile(context.Request.Path))
        {
            headers["Cross-Origin-Opener-Policy"] = CspProfiles.GoogleOpenerPolicy;
            headers["Referrer-Policy"] = CspProfiles.GoogleReferrerPolicy;
            headers.ContentSecurityPolicy = CspProfiles.Google;
        }
        else if (ListingPaths.UsesLocationProfile(context.Request.Path))
        {
            headers["Cross-Origin-Opener-Policy"] = "same-origin";

            // The map tiles come from another origin, whose usage policy wants a Referer: the site origin only (ADR-0019).
            // Only the pages that render the map get this; the search page joins in PR 2.
            var mapOrigin = ListingPaths.UsesMap(context.Request.Path) ? tileOrigin : null;
            headers["Referrer-Policy"] = mapOrigin is null ? "same-origin" : CspProfiles.LocationReferrerPolicy;
            headers["Permissions-Policy"] = CspProfiles.LocationPermissionsPolicy;
            headers.ContentSecurityPolicy = CspProfiles.LocationWithTiles(mapOrigin);
        }
        else if (tileOrigin is not null && ListingPaths.IsDetails(context.Request.Path) && context.Response.StatusCode == StatusCodes.Status200OK)
        {
            // The page of a listing draws a read-only map (FEAT-035): the default profile plus the tile origin and the site origin as Referer for the tile
            // server, and only for an answer that shows the page (200, any method: a form that is shown again with an error is the same page). An error answer,
            // a redirect or a look-alike path keeps the default profile. No blob: images, no geolocation.
            headers["Cross-Origin-Opener-Policy"] = "same-origin";
            headers["Referrer-Policy"] = CspProfiles.LocationReferrerPolicy;
            headers.ContentSecurityPolicy = CspProfiles.DefaultWithTiles(tileOrigin);
        }
        else
        {
            headers["Cross-Origin-Opener-Policy"] = "same-origin";

            // The page the e-mail link opens carries the token in its query string: it must never leave in a Referer header (FEAT-013).
            headers["Referrer-Policy"] = CspProfiles.UsesNoReferrerProfile(context.Request.Path) ? "no-referrer" : "same-origin";
            headers.ContentSecurityPolicy = CspProfiles.Default;
        }

        // HSTS only means something over https (browsers ignore it on http), and never on a developer machine.
        if (sendHsts && context.Request.IsHttps)
        {
            headers.StrictTransportSecurity = StrictTransportSecurity;
        }
    }

    private static string? TileOriginOf(MapOptions settings) => settings.Enabled ? MapOptions.TileOrigin(settings.TileUrlTemplate) : null;
}
