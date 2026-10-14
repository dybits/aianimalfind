namespace Main.Api.Hosting;

/// <summary>
/// Adds the baseline security headers to every response. The headers are applied when the response starts, so they are also present
/// on responses produced by the exception handler and the status code pages.
/// <para>
/// One Development-only exception exists: the Scalar UI gets no content security policy at all, because its scripts and styles would
/// be blocked by the strict one. Everywhere else, and in every other environment, the strict policy applies.
/// </para>
/// </summary>
internal sealed class SecurityHeadersMiddleware(RequestDelegate next, IHostEnvironment environment)
{
    internal const string ContentSecurityPolicy = "default-src 'none'; frame-ancestors 'none'";
    internal const string ScalarPathPrefix = "/scalar";

    public Task InvokeAsync(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var relaxed = environment.IsDevelopment() && context.Request.Path.StartsWithSegments(ScalarPathPrefix, StringComparison.OrdinalIgnoreCase);
        context.Response.OnStarting(static state =>
        {
            var (httpContext, isScalar) = ((HttpContext, bool))state;
            Apply(httpContext, isScalar);
            return Task.CompletedTask;
        }, (context, relaxed));

        return next(context);
    }

    private static void Apply(HttpContext context, bool relaxed)
    {
        var headers = context.Response.Headers;
        headers.XContentTypeOptions = "nosniff";
        headers.XFrameOptions = "DENY";
        headers["Referrer-Policy"] = "no-referrer";

        // The photo endpoint sets its own policy ("default-src 'none'"), which is the same string; never overwrite a stricter choice.
        if (!relaxed && !headers.ContainsKey("Content-Security-Policy"))
        {
            headers.ContentSecurityPolicy = ContentSecurityPolicy;
        }
    }
}
