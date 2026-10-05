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

    public static ProblemHttpResult EmailTaken() => TypedResults.Problem(
        statusCode: StatusCodes.Status409Conflict,
        title: "Conflict",
        detail: EmailTakenDetail,
        type: EmailTakenType);

    public static ProblemHttpResult InvalidCredentials() => Unauthorized(InvalidCredentialsDetail);

    public static ProblemHttpResult InvalidRefreshToken() => Unauthorized(InvalidRefreshTokenDetail);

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
