namespace Auth.Api.Hosting;

/// <summary>Marks an endpoint whose responses are sent with <c>Cache-Control: no-store</c>.</summary>
internal sealed record NoStoreMetadata;

/// <summary>Marks an endpoint whose JSON body is validated by FluentValidation before the handler runs.</summary>
/// <param name="RequestType">The validated request type.</param>
internal sealed record ValidatedBodyMetadata(Type RequestType);

/// <summary>Marks an endpoint whose responses may be cached publicly.</summary>
/// <param name="MaxAge">The <c>max-age</c> of the cache header.</param>
internal sealed record PublicCacheMetadata(TimeSpan MaxAge);

/// <summary>Marks an endpoint whose request body is capped below the global limit.</summary>
/// <param name="MaxBytes">The largest accepted body in bytes.</param>
internal sealed record BodyLimitMetadata(long MaxBytes);

/// <summary>Marks endpoints whose self-made problem responses get a <c>traceId</c>.</summary>
internal sealed record ProblemTraceIdMetadata;

/// <summary>
/// Adds an endpoint filter together with a marker in the endpoint metadata. Filters are not part of the built endpoint,
/// so the marker is what lets a unit test assert that an endpoint has the filter.
/// </summary>
internal static class EndpointFilterExtensions
{
    public static TBuilder WithNoStore<TBuilder>(this TBuilder builder)
        where TBuilder : IEndpointConventionBuilder
    {
        builder.WithMetadata(new NoStoreMetadata());
        return builder.AddEndpointFilter<TBuilder, NoStoreFilter>();
    }

    public static TBuilder WithBodyValidation<TBuilder, TRequest>(this TBuilder builder)
        where TBuilder : IEndpointConventionBuilder
        where TRequest : class
    {
        builder.WithMetadata(new ValidatedBodyMetadata(typeof(TRequest)));
        return builder.AddEndpointFilter<TBuilder, ValidationFilter<TRequest>>();
    }

    public static TBuilder WithPublicCache<TBuilder>(this TBuilder builder, TimeSpan maxAge)
        where TBuilder : IEndpointConventionBuilder
    {
        builder.WithMetadata(new PublicCacheMetadata(maxAge));
        return builder.AddEndpointFilter(new PublicCacheFilter(maxAge));
    }

    /// <summary>Caps the request body of this endpoint at <paramref name="maxBytes"/> (413 above it), below the global 8 KB limit.</summary>
    public static TBuilder WithBodyLimit<TBuilder>(this TBuilder builder, long maxBytes)
        where TBuilder : IEndpointConventionBuilder
    {
        builder.WithMetadata(new BodyLimitMetadata(maxBytes));
        return builder.AddEndpointFilter(new BodyLimitFilter(maxBytes));
    }

    public static TBuilder WithProblemTraceId<TBuilder>(this TBuilder builder)
        where TBuilder : IEndpointConventionBuilder
    {
        builder.WithMetadata(new ProblemTraceIdMetadata());
        return builder.AddEndpointFilter<TBuilder, ProblemTraceIdFilter>();
    }
}
