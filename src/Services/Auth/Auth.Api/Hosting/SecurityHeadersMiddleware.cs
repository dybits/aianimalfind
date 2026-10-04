namespace Auth.Api.Hosting;

/// <summary>
/// Adds the baseline security headers to every response. The headers are applied when the response starts,
/// so they are also present on responses produced by the exception handler and status code pages.
/// </summary>
internal sealed class SecurityHeadersMiddleware(RequestDelegate next, IHostEnvironment environment)
{
    internal const string ContentSecurityPolicy = "default-src 'none'; frame-ancestors 'none'";
    internal const string ScalarPathPrefix = "/scalar";

    public Task InvokeAsync(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        context.Response.OnStarting(static state =>
        {
            var (httpContext, relaxForDocs) = ((HttpContext, bool))state;
            Apply(httpContext, relaxForDocs);
            return Task.CompletedTask;
        }, (context, environment.IsDevelopment() && IsScalarPath(context.Request.Path)));

        return next(context);
    }

    private static bool IsScalarPath(PathString path) => path.StartsWithSegments(ScalarPathPrefix, StringComparison.OrdinalIgnoreCase);

    private static void Apply(HttpContext context, bool relaxContentSecurityPolicy)
    {
        var headers = context.Response.Headers;
        headers.XContentTypeOptions = "nosniff";
        headers.XFrameOptions = "DENY";
        headers["Referrer-Policy"] = "no-referrer";

        // The Scalar UI (Development only) loads scripts and styles that this policy would block.
        if (!relaxContentSecurityPolicy)
        {
            headers.ContentSecurityPolicy = ContentSecurityPolicy;
        }
    }
}
