using Microsoft.AspNetCore.Diagnostics;

namespace Main.Api.Hosting;

/// <summary>
/// Turns a request that could not be read (an unreadable form, a body that is too large, a wrong content type) into a short
/// ProblemDetails. The detail is a fixed sentence: it never names a field and never repeats a value the caller sent.
/// </summary>
internal sealed class BadRequestExceptionHandler(IProblemDetailsService problems) : IExceptionHandler
{
    internal const string TooLargeDetail = "The request body is larger than the allowed limit.";
    internal const string UnsupportedMediaTypeDetail = "The request content type must be multipart/form-data.";
    internal const string UnreadableDetail = "The request could not be read.";

    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        ArgumentNullException.ThrowIfNull(exception);

        if (exception is not BadHttpRequestException bad || bad.StatusCode < StatusCodes.Status400BadRequest)
        {
            return false;
        }

        httpContext.Response.StatusCode = bad.StatusCode;
        return await problems.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            ProblemDetails = { Status = bad.StatusCode, Detail = Describe(bad) },
        });
    }

    internal static string Describe(BadHttpRequestException exception) => exception.StatusCode switch
    {
        StatusCodes.Status413PayloadTooLarge => TooLargeDetail,
        StatusCodes.Status415UnsupportedMediaType => UnsupportedMediaTypeDetail,
        _ => UnreadableDetail,
    };
}
