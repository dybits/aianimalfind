using Auth.Api.Features.DevTools;

namespace Auth.Api.Hosting;

/// <summary>
/// Adds the baseline security headers to every response. The headers are applied when the response starts,
/// so they are also present on responses produced by the exception handler and status code pages.
/// <para>
/// Two Development-only exceptions exist, each for its own paths: the Scalar UI (no content security policy at all) and the
/// Google sign-in test page (<c>/dev/google-signin</c> and its script), which gets the policy that Google Identity Services
/// needs, a <c>Referrer-Policy</c> that lets Google see the origin, and <c>Cross-Origin-Opener-Policy:
/// same-origin-allow-popups</c> for its popup. Everywhere else, and in every other environment, the strict policy applies.
/// </para>
/// </summary>
internal sealed class SecurityHeadersMiddleware(RequestDelegate next, IHostEnvironment environment)
{
    internal const string ContentSecurityPolicy = "default-src 'none'; frame-ancestors 'none'";
    internal const string ScalarPathPrefix = "/scalar";

    /// <summary>
    /// The policy of the Google test page, following Google's guidance for Identity Services: scripts and frames only from
    /// the GIS client, connections to our own origin (the sign-in call) and to GIS, no inline script and no <c>eval</c>.
    /// </summary>
    internal const string GoogleTestPagePolicy =
        "default-src 'none'; " +
        "script-src 'self' https://accounts.google.com/gsi/client; " +
        "frame-src https://accounts.google.com/gsi/; " +
        "connect-src 'self' https://accounts.google.com/gsi/; " +
        "style-src https://accounts.google.com/gsi/style; " +
        "img-src 'self' data:; " +
        "base-uri 'none'; " +
        "form-action 'none'; " +
        "frame-ancestors 'none'";

    internal const string GoogleTestPageReferrerPolicy = "strict-origin-when-cross-origin";
    internal const string GoogleTestPageOpenerPolicy = "same-origin-allow-popups";

    private enum Profile
    {
        Strict,
        Scalar,
        GoogleTestPage,
    }

    public Task InvokeAsync(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        context.Response.OnStarting(static state =>
        {
            var (httpContext, profile) = ((HttpContext, Profile))state;
            Apply(httpContext, profile);
            return Task.CompletedTask;
        }, (context, ProfileOf(context.Request.Path)));

        return next(context);
    }

    private Profile ProfileOf(PathString path)
    {
        if (!environment.IsDevelopment())
        {
            return Profile.Strict;
        }

        if (IsScalarPath(path))
        {
            return Profile.Scalar;
        }

        return DevGoogleSignInPage.IsDevPagePath(path) ? Profile.GoogleTestPage : Profile.Strict;
    }

    private static bool IsScalarPath(PathString path) => path.StartsWithSegments(ScalarPathPrefix, StringComparison.OrdinalIgnoreCase);

    private static void Apply(HttpContext context, Profile profile)
    {
        var headers = context.Response.Headers;
        headers.XContentTypeOptions = "nosniff";
        headers.XFrameOptions = "DENY";
        headers["Referrer-Policy"] = profile == Profile.GoogleTestPage ? GoogleTestPageReferrerPolicy : "no-referrer";

        switch (profile)
        {
            case Profile.Scalar:
                // The Scalar UI (Development only) loads scripts and styles that the strict policy would block.
                break;

            case Profile.GoogleTestPage:
                headers.ContentSecurityPolicy = GoogleTestPagePolicy;
                headers["Cross-Origin-Opener-Policy"] = GoogleTestPageOpenerPolicy;
                break;

            default:
                headers.ContentSecurityPolicy = ContentSecurityPolicy;
                break;
        }
    }
}
