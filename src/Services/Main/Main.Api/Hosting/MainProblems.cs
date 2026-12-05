using System.Globalization;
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

    /// <summary>The name of the problem member that tells when a refused action may be tried again (<c>contact-cooldown</c>, <c>contact-daily-limit</c>).</summary>
    internal const string AvailableAgainAtKey = "availableAgainAt";

    /// <summary>The name of the problem member that carries the id of the request a refused match confirmation points at (<c>match-request-received</c>).</summary>
    internal const string RequestIdKey = "requestId";

    internal static string TypeOf(string code) => TypePrefix + code;

    /// <summary>A time as ISO 8601 UTC with whole seconds, rounded up so it is never earlier than the real time (<c>2026-10-29T14:30:00Z</c>).</summary>
    internal static string FormatUtc(DateTimeOffset time)
    {
        var utc = time.UtcDateTime;
        var remainder = utc.Ticks % TimeSpan.TicksPerSecond;
        if (remainder != 0)
        {
            utc = utc.AddTicks(TimeSpan.TicksPerSecond - remainder);
        }

        return utc.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
    }

    private static Dictionary<string, object?>? AvailableAgainAt(DateTimeOffset? time) =>
        time is { } value ? new Dictionary<string, object?> { [AvailableAgainAtKey] = FormatUtc(value) } : null;

    /// <summary>The one answer for unknown, deleted and hidden resources. No detail: it must not say which of the three it is.</summary>
    public static ProblemHttpResult NotFound() => TypedResults.Problem(
        statusCode: StatusCodes.Status404NotFound,
        title: "Not Found",
        type: NotFoundType);

    /// <summary>
    /// A valid token without a usable subject or email: 401 with a problem body like every other error. With a <paramref name="code"/>
    /// (<c>account-deleted</c>, FEAT-010) the type is the stable domain problem type the Web client maps.
    /// </summary>
    public static ProblemHttpResult Unauthorized(string? code = null) => TypedResults.Problem(
        statusCode: StatusCodes.Status401Unauthorized,
        title: "Unauthorized",
        type: code is null ? UnauthorizedType : TypeOf(code));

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

    /// <summary>The code of the refusal for an unverified e-mail address (FEAT-013).</summary>
    internal const string EmailNotVerifiedCode = "email-not-verified";

    /// <summary>
    /// The caller's e-mail address is not verified (FEAT-013): 403 <c>email-not-verified</c>. It says only something about the caller's own account,
    /// never whether a request, a listing or another user exists.
    /// </summary>
    public static ProblemHttpResult EmailNotVerified() => TypedResults.Problem(
        statusCode: StatusCodes.Status403Forbidden,
        title: "Verify your e-mail first",
        detail: "Verify your e-mail address to contact other users.",
        type: TypeOf(EmailNotVerifiedCode));

    /// <summary>Publishing a listing needs a verified e-mail address (FEAT-028, US-6): the same code and title, a detail that names the action.</summary>
    public static ProblemHttpResult EmailNotVerifiedForPublishing() => TypedResults.Problem(
        statusCode: StatusCodes.Status403Forbidden,
        title: "Verify your e-mail first",
        detail: "Verify your e-mail address to publish a listing.",
        type: TypeOf(EmailNotVerifiedCode));

    /// <summary>The 404 of a resource that is hidden by a stable code (<c>contact-request-not-found</c>); the same body for unknown and foreign.</summary>
    public static ProblemHttpResult NotFound(string code) => TypedResults.Problem(
        statusCode: StatusCodes.Status404NotFound,
        title: "Not Found",
        type: TypeOf(code));

    public static ProblemHttpResult Conflict(string code, DateTimeOffset? availableAgainAt = null, Guid? requestId = null)
    {
        var extensions = AvailableAgainAt(availableAgainAt);
        if (requestId is { } id)
        {
            extensions ??= [];
            extensions[RequestIdKey] = id.ToString("D", CultureInfo.InvariantCulture);
        }

        return TypedResults.Problem(
            statusCode: StatusCodes.Status409Conflict,
            title: "Conflict",
            type: TypeOf(code),
            extensions: extensions);
    }

    public static ProblemWithRetryAfter TooManyRequests(string code, TimeSpan retryAfter, DateTimeOffset? availableAgainAt = null) => new(
        TypedResults.Problem(
            statusCode: StatusCodes.Status429TooManyRequests,
            title: "Too Many Requests",
            type: TypeOf(code),
            extensions: AvailableAgainAt(availableAgainAt)),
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
            ResultStatus.Unauthorized => Unauthorized(result.Code),
            ResultStatus.Forbidden => Forbidden(result.Code),
            ResultStatus.Conflict => Conflict(result.Code ?? "conflict", result.AvailableAgainAt, result.RelatedId),
            ResultStatus.TooManyRequests => TooManyRequests(result.Code ?? "rate-limit", result.RetryAfter ?? TimeSpan.FromSeconds(60), result.AvailableAgainAt),
            ResultStatus.Unavailable => Unavailable(result.Code ?? "unavailable"),
            _ => throw new InvalidOperationException("A successful result has no problem response."),
        };
    }
}
