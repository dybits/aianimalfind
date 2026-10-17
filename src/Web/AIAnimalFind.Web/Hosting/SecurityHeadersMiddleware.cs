using Microsoft.Extensions.Options;

namespace AIAnimalFind.Web.Hosting;

/// <summary>
/// Adds the security headers of design section 7.3 to every response. They are applied when the response starts, so they are also
/// on the answers of the exception handler, the status code pages, redirects and static assets.
/// </summary>
internal sealed class SecurityHeadersMiddleware(RequestDelegate next, IHostEnvironment environment, IOptions<GoogleOptions> google)
{
    internal const string StrictTransportSecurity = "max-age=31536000; includeSubDomains";
    internal const string PermissionsPolicy = "camera=(), microphone=(), geolocation=()";

    public Task InvokeAsync(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var sendHsts = !environment.IsDevelopment();
        var googleEnabled = google.Value.Enabled;
        context.Response.OnStarting(static state =>
        {
            var (httpContext, hsts, googleOn) = ((HttpContext, bool, bool))state;
            Apply(httpContext, hsts, googleOn);
            return Task.CompletedTask;
        }, (context, sendHsts, googleEnabled));

        return next(context);
    }

    private static void Apply(HttpContext context, bool sendHsts, bool googleEnabled)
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
            headers["Referrer-Policy"] = "same-origin";
            headers["Permissions-Policy"] = CspProfiles.LocationPermissionsPolicy;
            headers.ContentSecurityPolicy = CspProfiles.Location;
        }
        else
        {
            headers["Cross-Origin-Opener-Policy"] = "same-origin";
            headers["Referrer-Policy"] = "same-origin";
            headers.ContentSecurityPolicy = CspProfiles.Default;
        }

        // HSTS only means something over https (browsers ignore it on http), and never on a developer machine.
        if (sendHsts && context.Request.IsHttps)
        {
            headers.StrictTransportSecurity = StrictTransportSecurity;
        }
    }
}
