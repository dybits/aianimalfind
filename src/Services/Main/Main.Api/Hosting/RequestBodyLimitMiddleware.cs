using Microsoft.AspNetCore.Http.Features;

namespace Main.Api.Hosting;

/// <summary>
/// Sets the largest request body an endpoint accepts. Above the default for the endpoints that accept an upload (the multipart create and
/// edit endpoints), below it for the small JSON bodies of FEAT-011 (4 KB). Every other endpoint accepts at most
/// <see cref="RequestBodyLimitMiddleware.DefaultMaxBodyBytes"/>.
/// </summary>
/// <param name="MaxBytes">The largest accepted request body in bytes.</param>
internal sealed record UploadBodyLimitMetadata(long MaxBytes);

/// <summary>
/// Rejects requests that announce a body larger than the endpoint's limit with <c>413</c> and a ProblemDetails body, before anything
/// reads it (US-8/S3), and raises Kestrel's global 64 KB limit to the endpoint's limit for upload endpoints and signed-in callers only (a second pass after authentication). Kestrel enforces
/// the limit for bodies without a <c>Content-Length</c> as well.
/// </summary>
internal sealed class RequestBodyLimitMiddleware(RequestDelegate next, IProblemDetailsService problems, bool raiseLimit = true)
{
    /// <summary>The largest accepted request body in bytes on every endpoint without <see cref="UploadBodyLimitMetadata"/>.</summary>
    public const long DefaultMaxBodyBytes = 64 * 1024;

    public async Task InvokeAsync(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var limit = context.GetEndpoint()?.Metadata.GetMetadata<UploadBodyLimitMetadata>()?.MaxBytes ?? DefaultMaxBodyBytes;

        if (raiseLimit)
        {
            // Second pass, after authentication: only a signed-in caller gets the larger limit, so Kestrel never drains 30 MB of an
            // anonymous request that is about to be answered 401.
            var feature = context.Features.Get<IHttpMaxRequestBodySizeFeature>();
            if (limit > DefaultMaxBodyBytes && context.User.Identity?.IsAuthenticated == true && feature is { IsReadOnly: false })
            {
                feature.MaxRequestBodySize = limit;
            }

            // A smaller limit than Kestrel's 64 KB (a JSON body of a few bytes) also holds for a body sent without a Content-Length, and for
            // anyone, signed in or not: lowering the limit costs nothing.
            if (limit < DefaultMaxBodyBytes && feature is { IsReadOnly: false })
            {
                feature.MaxRequestBodySize = limit;
            }

            await next(context);
            return;
        }

        // First pass, before authentication: announced size only.

        if (context.Request.ContentLength > limit)
        {
            context.Response.StatusCode = StatusCodes.Status413PayloadTooLarge;
            if (context.GetEndpoint()?.Metadata.GetMetadata<NoStoreMetadata>() is not null)
            {
                NoStoreFilter.Apply(context.Response.Headers);
            }

            await problems.TryWriteAsync(new ProblemDetailsContext
            {
                HttpContext = context,
                ProblemDetails =
                {
                    Status = StatusCodes.Status413PayloadTooLarge,
                    Title = "Payload Too Large",
                    Detail = BadRequestExceptionHandler.TooLargeDetail,
                    Type = "https://tools.ietf.org/html/rfc9110#section-15.5.14",
                },
            });
            return;
        }

        await next(context);
    }
}
