using Microsoft.AspNetCore.Http.HttpResults;

namespace Auth.Api.Hosting;

/// <summary>
/// The fixed ProblemDetails responses of the Auth API. The authentication failures are static on purpose: unknown email,
/// wrong password and locked account must be indistinguishable (BR-5).
/// </summary>
internal static class Problems
{
    internal const string EmailTakenType = "https://aianimalfind.dev/problems/email-taken";
    internal const string UnauthorizedType = "https://tools.ietf.org/html/rfc9110#section-15.5.2";
    internal const string InvalidCredentialsDetail = "Invalid email or password.";
    internal const string InvalidRefreshTokenDetail = "Invalid refresh token.";
    internal const string EmailTakenDetail = "An account with this email already exists.";

    internal const string GoogleSignInFailedDetail = "Google sign-in failed.";
    internal const string GoogleEmailNotVerifiedDetail = "Your Google email address is not verified.";
    internal const string GoogleLinkNotAllowedDetail = "This email address cannot be linked automatically. Sign in with your password.";
    internal const string GoogleSubjectConflictDetail = "This Google account cannot be used to sign in to this account.";
    internal const string GoogleRaceConflictDetail = "The sign-in conflicted with another request. Please try again.";
    internal const string GoogleUnavailableDetail = "Google sign-in is temporarily unavailable.";
    internal const string GoogleLinkNotAllowedType = "https://aianimalfind.dev/problems/google-link-not-allowed";
    internal const string GoogleSubjectConflictType = "https://aianimalfind.dev/problems/google-account-conflict";
    internal const string GoogleRaceConflictType = "https://aianimalfind.dev/problems/sign-in-conflict";
    internal const string ServiceUnavailableType = "https://tools.ietf.org/html/rfc9110#section-15.6.4";

    /// <summary>How long a client should wait before retrying a Google sign-in that failed because Google's keys are unavailable.</summary>
    internal static readonly TimeSpan GoogleRetryAfter = TimeSpan.FromSeconds(30);

    public static ProblemHttpResult EmailTaken() => TypedResults.Problem(
        statusCode: StatusCodes.Status409Conflict,
        title: "Conflict",
        detail: EmailTakenDetail,
        type: EmailTakenType);

    public static ProblemHttpResult InvalidCredentials() => Unauthorized(InvalidCredentialsDetail);

    public static ProblemHttpResult InvalidRefreshToken() => Unauthorized(InvalidRefreshTokenDetail);

    /// <summary>Any invalid Google proof (forged, expired, replayed, wrong audience, ...): one text, whatever the reason.</summary>
    public static ProblemHttpResult GoogleSignInFailed() => Unauthorized(GoogleSignInFailedDetail);

    /// <summary>Only for an otherwise valid proof of the caller's own Google account.</summary>
    public static ProblemHttpResult GoogleEmailNotVerified() => Unauthorized(GoogleEmailNotVerifiedDetail);

    /// <summary>The email matches a password account that Google may not vouch for (DQ1).</summary>
    public static ProblemHttpResult GoogleLinkNotAllowed() => TypedResults.Problem(
        statusCode: StatusCodes.Status409Conflict,
        title: "Conflict",
        detail: GoogleLinkNotAllowedDetail,
        type: GoogleLinkNotAllowedType);

    /// <summary>The email belongs to an account with a different Google identity.</summary>
    public static ProblemHttpResult GoogleSubjectConflict() => TypedResults.Problem(
        statusCode: StatusCodes.Status409Conflict,
        title: "Conflict",
        detail: GoogleSubjectConflictDetail,
        type: GoogleSubjectConflictType);

    /// <summary>A concurrent request won the race twice; the client may simply try again (with a new Google token).</summary>
    public static ProblemHttpResult GoogleRaceConflict() => TypedResults.Problem(
        statusCode: StatusCodes.Status409Conflict,
        title: "Conflict",
        detail: GoogleRaceConflictDetail,
        type: GoogleRaceConflictType);

    /// <summary>Google's signing keys cannot be obtained: <c>503</c> with <c>Retry-After: 30</c>. Password login is unaffected.</summary>
    public static ProblemWithRetryAfter GoogleUnavailable() => new(
        TypedResults.Problem(
            statusCode: StatusCodes.Status503ServiceUnavailable,
            title: "Service Unavailable",
            detail: GoogleUnavailableDetail,
            type: ServiceUnavailableType),
        GoogleRetryAfter);

    /// <summary>An internal failure. No detail is given; the cause is in the log.</summary>
    public static ProblemHttpResult ServerError() => TypedResults.Problem(
        statusCode: StatusCodes.Status500InternalServerError,
        title: "An error occurred while processing your request.",
        type: "https://tools.ietf.org/html/rfc9110#section-15.6.1");

    private static ProblemHttpResult Unauthorized(string detail) => TypedResults.Problem(
        statusCode: StatusCodes.Status401Unauthorized,
        title: "Unauthorized",
        detail: detail,
        type: UnauthorizedType);
}
