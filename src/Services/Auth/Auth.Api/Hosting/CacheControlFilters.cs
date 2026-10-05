namespace Auth.Api.Hosting;

/// <summary>Sets <c>Cache-Control: no-store</c> (and <c>Pragma: no-cache</c>) on responses that carry tokens or account data.</summary>
internal sealed class NoStoreFilter : IEndpointFilter
{
    public ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);

        var headers = context.HttpContext.Response.Headers;
        headers.CacheControl = "no-store";
        headers.Pragma = "no-cache";

        return next(context);
    }
}

/// <summary>Sets a public <c>Cache-Control</c> header on responses that are safe to cache (the JWKS document).</summary>
internal sealed class PublicCacheFilter(TimeSpan maxAge) : IEndpointFilter
{
    public ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);

        context.HttpContext.Response.Headers.CacheControl = $"public, max-age={(int)maxAge.TotalSeconds}";

        return next(context);
    }
}
