namespace Main.Api.Hosting;

/// <summary>Sets <c>Cache-Control: no-store</c> (and <c>Pragma: no-cache</c>) on responses that carry personal data.</summary>
internal sealed class NoStoreFilter : IEndpointFilter
{
    public ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);

        Apply(context.HttpContext.Response.Headers);

        return next(context);
    }

    /// <summary>Sets <c>Cache-Control: no-store</c> and <c>Pragma: no-cache</c>.</summary>
    public static void Apply(IHeaderDictionary headers)
    {
        ArgumentNullException.ThrowIfNull(headers);
        headers.CacheControl = "no-store";
        headers.Pragma = "no-cache";
    }
}

/// <summary>Marks an endpoint whose responses are sent with <c>Cache-Control: no-store</c>.</summary>
internal sealed record NoStoreMetadata;

/// <summary>Marks endpoints whose self-made problem responses get a <c>traceId</c>.</summary>
internal sealed record ProblemTraceIdMetadata;

/// <summary>
/// Adds an endpoint filter together with a marker in the endpoint metadata. Filters are not part of the built endpoint, so the marker is
/// what lets a unit test assert that an endpoint has the filter.
/// </summary>
internal static class EndpointFilterExtensions
{
    public static TBuilder WithNoStore<TBuilder>(this TBuilder builder)
        where TBuilder : IEndpointConventionBuilder
    {
        builder.WithMetadata(new NoStoreMetadata());
        return builder.AddEndpointFilter<TBuilder, NoStoreFilter>();
    }

    /// <summary>After a successful write, refreshes the <c>email_verified</c> snapshot of the author (FEAT-025); never fails the request.</summary>
    public static TBuilder SyncEmailVerified<TBuilder>(this TBuilder builder)
        where TBuilder : IEndpointConventionBuilder
    {
        builder.WithMetadata(new SyncEmailVerifiedMetadata());
        return builder.AddEndpointFilter<TBuilder, SyncEmailVerifiedFilter>();
    }

    public static TBuilder WithProblemTraceId<TBuilder>(this TBuilder builder)
        where TBuilder : IEndpointConventionBuilder
    {
        builder.WithMetadata(new ProblemTraceIdMetadata());
        return builder.AddEndpointFilter<TBuilder, ProblemTraceIdFilter>();
    }

    /// <summary>
    /// Refuses unverified callers with <c>403 email-not-verified</c> before the handler (FEAT-013). The filter runs after the endpoint is chosen and the
    /// token is validated, and leaves callers without a usable token to the endpoint (401).
    /// </summary>
    public static TBuilder RequireVerifiedEmail<TBuilder>(this TBuilder builder, string action)
        where TBuilder : IEndpointConventionBuilder
    {
        builder.WithMetadata(new RequiresVerifiedEmailMetadata(action));
        return builder.AddEndpointFilter(new RequireVerifiedEmailFilter(action));
    }
}
