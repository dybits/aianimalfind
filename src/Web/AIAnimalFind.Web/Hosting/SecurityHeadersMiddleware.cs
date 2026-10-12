namespace AIAnimalFind.Web.Hosting;

/// <summary>
/// Adds the security headers of design section 7.3 to every response. They are applied when the response starts, so they are also
/// on the answers of the exception handler, the status code pages, redirects and static assets.
/// </summary>
internal sealed class SecurityHeadersMiddleware(RequestDelegate next, IHostEnvironment environment)
{
    internal const string StrictTransportSecurity = "max-age=31536000; includeSubDomains";
    internal const string PermissionsPolicy = "camera=(), microphone=(), geolocation=()";

    public Task InvokeAsync(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var sendHsts = !environment.IsDevelopment();
        context.Response.OnStarting(static state =>
        {
            var (httpContext, hsts) = ((HttpContext, bool))state;
            Apply(httpContext, hsts);
            return Task.CompletedTask;
        }, (context, sendHsts));

        return next(context);
    }

    private static void Apply(HttpContext context, bool sendHsts)
    {
        var headers = context.Response.Headers;
        headers.XContentTypeOptions = "nosniff";
        headers.XFrameOptions = "DENY";
        headers["Cross-Origin-Opener-Policy"] = "same-origin";
        headers["Referrer-Policy"] = "same-origin";
        headers["Permissions-Policy"] = PermissionsPolicy;
        headers.ContentSecurityPolicy = CspProfiles.Default;

        // HSTS only means something over https (browsers ignore it on http), and never on a developer machine.
        if (sendHsts && context.Request.IsHttps)
        {
            headers.StrictTransportSecurity = StrictTransportSecurity;
        }
    }
}
