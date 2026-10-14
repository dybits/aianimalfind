using Microsoft.AspNetCore.Http.Features;

namespace Main.Api.Hosting;

/// <summary>
/// Marks the endpoints that accept an upload and so a request body above the default limit (the multipart create and, later,
/// edit endpoints). Every other endpoint accepts at most <see cref="RequestBodyLimitMiddleware.DefaultMaxBodyBytes"/>.
/// </summary>
/// <param name="MaxBytes">The largest accepted request body in bytes.</param>
internal sealed record UploadBodyLimitMetadata(long MaxBytes);

/// <summary>
/// Rejects requests that announce a body larger than the endpoint's limit with <c>413</c> and a ProblemDetails body, before anything
/// reads it (US-8/S3), and raises Kestrel's global 64 KB limit to the endpoint's limit for upload endpoints only. Kestrel enforces
/// the limit for bodies without a <c>Content-Length</c> as well.
/// </summary>
internal sealed class RequestBodyLimitMiddleware(RequestDelegate next, IProblemDetailsService problems)
{
    /// <summary>The largest accepted request body in bytes on every endpoint without <see cref="UploadBodyLimitMetadata"/>.</summary>
    public const long DefaultMaxBodyBytes = 64 * 1024;

    public async Task InvokeAsync(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var limit = context.GetEndpoint()?.Metadata.GetMetadata<UploadBodyLimitMetadata>()?.MaxBytes ?? DefaultMaxBodyBytes;

        if (context.Request.ContentLength > limit)
        {
            context.Response.StatusCode = StatusCodes.Status413PayloadTooLarge;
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

        var feature = context.Features.Get<IHttpMaxRequestBodySizeFeature>();
        if (feature is { IsReadOnly: false })
        {
            feature.MaxRequestBodySize = limit;
        }

        await next(context);
    }
}
