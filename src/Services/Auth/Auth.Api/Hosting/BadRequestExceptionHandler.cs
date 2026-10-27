using System.Text.Json;
using Microsoft.AspNetCore.Diagnostics;

namespace Auth.Api.Hosting;

/// <summary>
/// Turns a request that could not be read (malformed JSON, a field of the wrong type, a body that is too large, a wrong
/// content type) into a short ProblemDetails with a <c>detail</c> a client can show. The detail names the field at most
/// (only the fields of this API's request bodies) and never repeats a value the caller sent.
/// </summary>
internal sealed class BadRequestExceptionHandler(IProblemDetailsService problems) : IExceptionHandler
{
    internal const string TooLargeDetail = "The request body is larger than the allowed limit.";
    internal const string UnsupportedMediaTypeDetail = "The request content type must be application/json.";
    internal const string NotJsonDetail = "The request body is not valid JSON or is not a JSON object.";
    internal const string UnreadableDetail = "The request could not be read.";

    private static readonly string[] _knownFields = ["email", "password", "refreshToken", "role", "confirmationWord"];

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
        StatusCodes.Status400BadRequest => DescribeBadRequest(exception),
        _ => UnreadableDetail,
    };

    private static string DescribeBadRequest(BadHttpRequestException exception)
    {
        var json = FindJsonException(exception);
        if (json is null)
        {
            return UnreadableDetail;
        }

        var field = IsSyntaxError(json) ? null : FieldOf(json.Path);
        return field is null
            ? NotJsonDetail
            : $"The field '{field}' has a value of the wrong type.";
    }

    private static JsonException? FindJsonException(Exception exception)
    {
        for (var inner = exception.InnerException; inner is not null; inner = inner.InnerException)
        {
            if (inner is JsonException json)
            {
                return json;
            }
        }

        return null;
    }

    /// <summary>
    /// Invalid JSON text (a truncated or malformed body) is reported by the serializer with the path reached so far, which
    /// would wrongly blame a field. The reader's own exception is in the chain for those errors (its type is internal).
    /// </summary>
    private static bool IsSyntaxError(JsonException exception)
    {
        for (var inner = exception.InnerException; inner is not null; inner = inner.InnerException)
        {
            if (inner.GetType().Name == "JsonReaderException")
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The known request field at the start of a JSON path such as <c>$.email</c>; anything else is not echoed.</summary>
    private static string? FieldOf(string? path)
    {
        if (path is null || !path.StartsWith("$.", StringComparison.Ordinal))
        {
            return null;
        }

        var name = path.AsSpan(2);
        var end = name.IndexOfAny('.', '[');
        var first = (end < 0 ? name : name[..end]).ToString();
        return _knownFields.Contains(first, StringComparer.Ordinal) ? first : null;
    }
}
