namespace AIAnimalFind.Web.Hosting;

/// <summary>
/// Marks every page and BFF response as not cacheable, so the Back button after sign-out never shows a protected page (US-4/S6,
/// US-8). Responses that already chose a cache policy keep it: that is how static assets (fingerprinted, long-lived) stay
/// cacheable. The check runs when the response starts, after the endpoint has set its own headers.
/// </summary>
internal sealed class NoStoreMiddleware(RequestDelegate next)
{
    internal const string CacheControlValue = "no-store, no-cache";
    internal const string PragmaValue = "no-cache";

    public Task InvokeAsync(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        context.Response.OnStarting(static state =>
        {
            var headers = ((HttpContext)state).Response.Headers;
            if (!headers.ContainsKey("Cache-Control"))
            {
                headers.CacheControl = CacheControlValue;
                headers.Pragma = PragmaValue;
            }

            return Task.CompletedTask;
        }, context);

        return next(context);
    }
}
