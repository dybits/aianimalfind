using Main.Application.Results;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Main.Api.Hosting;

/// <summary>
/// The fixed ProblemDetails responses of the Main API (RFC 9457). The <c>type</c> of the domain problems is
/// <c>https://aianimalfind.dev/problems/&lt;code&gt;</c> with the stable code the Web client maps to its own text; the <c>detail</c>
/// is a fixed sentence without user data, and validation problems carry codes only.
/// </summary>
internal static class MainProblems
{
    internal const string TypePrefix = "https://aianimalfind.dev/problems/";
    internal const string UnauthorizedType = "https://tools.ietf.org/html/rfc9110#section-15.5.2";
    internal const string ForbiddenType = "https://tools.ietf.org/html/rfc9110#section-15.5.4";
    internal const string NotFoundType = "https://tools.ietf.org/html/rfc9110#section-15.5.5";
    internal const string ServiceUnavailableType = "https://tools.ietf.org/html/rfc9110#section-15.6.4";
    internal const string ServerErrorType = "https://tools.ietf.org/html/rfc9110#section-15.6.1";

    /// <summary>The code of a closed listing opened by someone other than its author (410).</summary>
    internal const string ListingClosedCode = "listing-closed";

    /// <summary>The code of a failure to fetch Auth's signing keys: authenticated endpoints answer 503 instead of 401 (plan D5).</summary>
    internal const string AuthKeysUnavailableCode = "auth-keys-unavailable";

    /// <summary>The code of a failed live role check: Auth could not be asked, so a staff action fails closed (503).</summary>
    internal const string RoleCheckUnavailableCode = "role-check-unavailable";

    /// <summary>How long a client should wait before retrying after an outage of a dependency.</summary>
    internal static readonly TimeSpan UnavailableRetryAfter = TimeSpan.FromSeconds(30);

    internal static string TypeOf(string code) => TypePrefix + code;

    /// <summary>The one answer for unknown, deleted and hidden resources. No detail: it must not say which of the three it is.</summary>
    public static ProblemHttpResult NotFound() => TypedResults.Problem(
        statusCode: StatusCodes.Status404NotFound,
        title: "Not Found",
        type: NotFoundType);

    /// <summary>A 404 with a stable code in the type (the matches endpoints); the same body for every reason it can have.</summary>
    public static ProblemHttpResult NotFound(string code) => TypedResults.Problem(
        statusCode: StatusCodes.Status404NotFound,
        title: "Not Found",
        type: TypeOf(code));

    /// <summary>A valid token without a usable subject or email: 401 with a problem body like every other error.</summary>
    public static ProblemHttpResult Unauthorized() => TypedResults.Problem(
        statusCode: StatusCodes.Status401Unauthorized,
        title: "Unauthorized",
        type: UnauthorizedType);

    /// <summary>A Closed listing opened by someone other than its author: 410 with no details of the listing.</summary>
    public static ProblemHttpResult Gone() => TypedResults.Problem(
        statusCode: StatusCodes.Status410Gone,
        title: "Gone",
        type: TypeOf(ListingClosedCode));

    /// <summary>The caller may not do this (403): a domain refusal with a stable code (<c>own-listing</c>) or, without a code, a missing permission.</summary>
    public static ProblemHttpResult Forbidden(string? code = null) => TypedResults.Problem(
        statusCode: StatusCodes.Status403Forbidden,
        title: "Forbidden",
        type: code is null ? ForbiddenType : TypeOf(code));

    public static ProblemHttpResult Conflict(string code) => TypedResults.Problem(
        statusCode: StatusCodes.Status409Conflict,
        title: "Conflict",
        type: TypeOf(code));

    public static ProblemWithRetryAfter TooManyRequests(string code, TimeSpan retryAfter) => new(
        TypedResults.Problem(
            statusCode: StatusCodes.Status429TooManyRequests,
            title: "Too Many Requests",
            type: TypeOf(code)),
        retryAfter);

    public static ProblemWithRetryAfter Unavailable(string code) => new(
        TypedResults.Problem(
            statusCode: StatusCodes.Status503ServiceUnavailable,
            title: "Service Unavailable",
            type: TypeOf(code)),
        UnavailableRetryAfter);

    public static ValidationProblem Validation(IReadOnlyDictionary<string, string[]> errors)
    {
        ArgumentNullException.ThrowIfNull(errors);

        return TypedResults.ValidationProblem(errors.ToDictionary(entry => entry.Key, entry => entry.Value));
    }

    /// <summary>The request body was not a readable multipart form (malformed, a value or body above the limits). No value is echoed.</summary>
    public static ProblemHttpResult Unreadable() => TypedResults.Problem(
        statusCode: StatusCodes.Status400BadRequest,
        title: "Bad Request",
        detail: BadRequestExceptionHandler.UnreadableDetail,
        type: "https://tools.ietf.org/html/rfc9110#section-15.5.1");

    /// <summary>A body that is not <c>multipart/form-data</c>.</summary>
    public static ProblemHttpResult UnsupportedMediaType() => TypedResults.Problem(
        statusCode: StatusCodes.Status415UnsupportedMediaType,
        title: "Unsupported Media Type",
        detail: BadRequestExceptionHandler.UnsupportedMediaTypeDetail,
        type: "https://tools.ietf.org/html/rfc9110#section-15.5.16");

    /// <summary>An internal failure. No detail is given; the cause is in the log.</summary>
    public static ProblemHttpResult ServerError() => TypedResults.Problem(
        statusCode: StatusCodes.Status500InternalServerError,
        title: "An error occurred while processing your request.",
        type: ServerErrorType);

    /// <summary>
    /// Maps a failed use case to its problem response; <paramref name="result"/> must not be a success. Every failure of every use
    /// case ends here, so a status always has one shape.
    /// </summary>
    public static IResult FromFailure<T>(OperationResult<T> result)
    {
        ArgumentNullException.ThrowIfNull(result);

        return result.Status switch
        {
            ResultStatus.Invalid => Validation(result.Errors),
            ResultStatus.NotFound => result.Code is null ? NotFound() : NotFound(result.Code),
            ResultStatus.Gone => Gone(),
            ResultStatus.Forbidden => Forbidden(result.Code),
            ResultStatus.Conflict => Conflict(result.Code ?? "conflict"),
            ResultStatus.TooManyRequests => TooManyRequests(result.Code ?? "rate-limit", result.RetryAfter ?? TimeSpan.FromSeconds(60)),
            ResultStatus.Unavailable => Unavailable(result.Code ?? "unavailable"),
            _ => throw new InvalidOperationException("A successful result has no problem response."),
        };
    }
}
