using Microsoft.AspNetCore.Http.Features;

namespace Auth.Api.Hosting;

/// <summary>
/// A per-endpoint request body cap. A body that announces more than the cap gets <c>413</c> before anything reads it; a body without a
/// <c>Content-Length</c> (chunked) is limited through Kestrel's per-request limit, so reading past the cap fails with the same 413.
/// The global limit (<see cref="RequestBodyLimitMiddleware.MaxBodyBytes"/>) still applies to every other endpoint.
/// </summary>
internal sealed class BodyLimitFilter(long maxBytes) : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);

        var request = context.HttpContext.Request;
        if (request.ContentLength > maxBytes)
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status413PayloadTooLarge,
                title: "Payload Too Large",
                detail: BadRequestExceptionHandler.TooLargeDetail,
                type: "https://tools.ietf.org/html/rfc9110#section-15.5.14");
        }

        var feature = context.HttpContext.Features.Get<IHttpMaxRequestBodySizeFeature>();
        if (feature is { IsReadOnly: false } && (feature.MaxRequestBodySize is null || feature.MaxRequestBodySize > maxBytes))
        {
            feature.MaxRequestBodySize = maxBytes;
        }

        return await next(context);
    }
}
