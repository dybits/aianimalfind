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

    internal const string ForbiddenType = "https://tools.ietf.org/html/rfc9110#section-15.5.4";
    internal const string NotFoundType = "https://tools.ietf.org/html/rfc9110#section-15.5.5";
    internal const string UserNotFoundDetail = "User not found.";
    internal const string LastAdminDetail = "The last Admin cannot be removed.";
    internal const string RoleNotEligibleDetail = "The user's email address is not proven: it must be verified with the link we sent, or come from a Google sign-in that Google vouches for.";
    internal const string RoleChangeInProgressDetail = "Another role change is in progress. Try again.";
    internal const string InvalidRoleMessage = "Role must be Moderator or Admin.";
    internal const string LastAdminType = "https://aianimalfind.dev/problems/last-admin";
    internal const string RoleNotEligibleType = "https://aianimalfind.dev/problems/role-not-eligible";
    internal const string RoleChangeInProgressType = "https://aianimalfind.dev/problems/role-change-in-progress";

    internal const string AccountDeletedType = "https://aianimalfind.dev/problems/account-deleted";
    internal const string AccountDeletedDetail = "This account has been deleted.";
    internal const string ReauthenticationFailedType = "https://aianimalfind.dev/problems/reauthentication-failed";
    internal const string PasswordIncorrectMessage = "The password is incorrect.";
    internal const string ConfirmationWordMessage = "Type DELETE to confirm.";
    internal const string ReauthenticationLockedType = "https://aianimalfind.dev/problems/reauthentication-locked";
    internal const string ReauthenticationLockedDetail = "Too many incorrect attempts. Try again later.";
    internal const string AccountLastAdminDetail = "You are the last Admin. Make another user an Admin first.";
    internal const string DatabaseUnavailableType = "https://aianimalfind.dev/problems/database-unavailable";
    internal const string DatabaseUnavailableDetail = "The service is temporarily unavailable. Try again.";

    internal const string VerificationLinkInvalidType = "https://aianimalfind.dev/problems/verification-link-invalid";
    internal const string VerificationLinkInvalidDetail = "This verification link is not valid.";
    internal const string VerificationLinkExpiredType = "https://aianimalfind.dev/problems/verification-link-expired";
    internal const string VerificationLinkExpiredDetail = "This verification link has expired.";
    internal const string VerificationLinkNoLongerValidType = "https://aianimalfind.dev/problems/verification-link-no-longer-valid";
    internal const string VerificationLinkNoLongerValidDetail = "This verification link is no longer valid.";
    internal const string VerificationResendCooldownType = "https://aianimalfind.dev/problems/verification-resend-cooldown";
    internal const string VerificationResendCooldownDetail = "Wait before requesting another verification link.";
    internal const string VerificationResendHourlyLimitType = "https://aianimalfind.dev/problems/verification-resend-hourly-limit";
    internal const string VerificationResendHourlyLimitDetail = "Too many verification links were requested. Try again later.";
    internal const string VerificationEmailUnavailableType = "https://aianimalfind.dev/problems/verification-email-unavailable";
    internal const string VerificationEmailUnavailableDetail = "The verification e-mail could not be sent now. Try again in a few minutes.";

    /// <summary>How long a client should wait before retrying a verification mail that could not be sent (budget used up or provider failure).</summary>
    internal static readonly TimeSpan VerificationEmailRetryAfter = TimeSpan.FromMinutes(1);

    /// <summary>How long a client should wait before retrying after the database could not be used.</summary>
    internal static readonly TimeSpan DatabaseRetryAfter = TimeSpan.FromSeconds(30);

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

    /// <summary>The caller is authenticated but no longer holds Admin (re-checked under the role lock). No detail is given.</summary>
    public static ProblemHttpResult Forbidden() => TypedResults.Problem(
        statusCode: StatusCodes.Status403Forbidden,
        title: "Forbidden",
        type: ForbiddenType);

    /// <summary>The target account of a role change does not exist (only ever answered to an Admin).</summary>
    public static ProblemHttpResult UserNotFound() => TypedResults.Problem(
        statusCode: StatusCodes.Status404NotFound,
        title: "Not Found",
        detail: UserNotFoundDetail,
        type: NotFoundType);

    /// <summary>The revoke would leave the platform without an Admin.</summary>
    public static ProblemHttpResult LastAdmin() => TypedResults.Problem(
        statusCode: StatusCodes.Status409Conflict,
        title: "Conflict",
        detail: LastAdminDetail,
        type: LastAdminType);

    /// <summary>Moderator and Admin need an account whose email is proven (ADR-0041).</summary>
    public static ProblemHttpResult RoleNotEligible() => TypedResults.Problem(
        statusCode: StatusCodes.Status409Conflict,
        title: "Conflict",
        detail: RoleNotEligibleDetail,
        type: RoleNotEligibleType);

    /// <summary>The role lock timed out because another role change was running.</summary>
    public static ProblemHttpResult RoleChangeInProgress() => TypedResults.Problem(
        statusCode: StatusCodes.Status409Conflict,
        title: "Conflict",
        detail: RoleChangeInProgressDetail,
        type: RoleChangeInProgressType);

    /// <summary>The account was deleted already (a second submit, another device): <c>410</c>.</summary>
    public static ProblemHttpResult AccountDeleted() => TypedResults.Problem(
        statusCode: StatusCodes.Status410Gone,
        title: "Gone",
        detail: AccountDeletedDetail,
        type: AccountDeletedType);

    /// <summary>
    /// The password or the confirmation word is wrong, missing, or sent for the other method: <c>400</c> with the field the caller must
    /// fill. The text is fixed; nothing the caller sent is repeated.
    /// </summary>
    public static ValidationProblem ReauthenticationFailed(string field, string message) => TypedResults.ValidationProblem(
        new Dictionary<string, string[]> { [field] = [message] },
        type: ReauthenticationFailedType);

    /// <summary>The caller is the only Admin and cannot delete the account (US-3).</summary>
    public static ProblemHttpResult AccountLastAdmin() => TypedResults.Problem(
        statusCode: StatusCodes.Status409Conflict,
        title: "Conflict",
        detail: AccountLastAdminDetail,
        type: LastAdminType);

    /// <summary>The login attempt budget is spent or the account is locked: <c>429</c> with <c>Retry-After</c>.</summary>
    public static ProblemWithRetryAfter ReauthenticationLocked(TimeSpan retryAfter) => new(
        TypedResults.Problem(
            statusCode: StatusCodes.Status429TooManyRequests,
            title: "Too Many Requests",
            detail: ReauthenticationLockedDetail,
            type: ReauthenticationLockedType),
        retryAfter);

    /// <summary>The database could not be used (for example a paused serverless database): <c>503</c> with <c>Retry-After: 30</c>.</summary>
    public static ProblemWithRetryAfter DatabaseUnavailable() => new(
        TypedResults.Problem(
            statusCode: StatusCodes.Status503ServiceUnavailable,
            title: "Service Unavailable",
            detail: DatabaseUnavailableDetail,
            type: DatabaseUnavailableType),
        DatabaseRetryAfter);

    /// <summary>A malformed or unknown verification token: the same <c>400</c> for both, no hint whether an account exists.</summary>
    public static ProblemHttpResult VerificationLinkInvalid() => TypedResults.Problem(
        statusCode: StatusCodes.Status400BadRequest,
        title: "Bad Request",
        detail: VerificationLinkInvalidDetail,
        type: VerificationLinkInvalidType);

    /// <summary>The link is older than its lifetime: <c>410</c>.</summary>
    public static ProblemHttpResult VerificationLinkExpired() => TypedResults.Problem(
        statusCode: StatusCodes.Status410Gone,
        title: "Gone",
        detail: VerificationLinkExpiredDetail,
        type: VerificationLinkExpiredType);

    /// <summary>The link was used or replaced by a newer one: <c>410</c>.</summary>
    public static ProblemHttpResult VerificationLinkNoLongerValid() => TypedResults.Problem(
        statusCode: StatusCodes.Status410Gone,
        title: "Gone",
        detail: VerificationLinkNoLongerValidDetail,
        type: VerificationLinkNoLongerValidType);

    /// <summary>A resend inside the cooldown: <c>429</c> with <c>Retry-After</c> and <c>retryAt</c> (UTC).</summary>
    public static ProblemWithRetryAfter VerificationResendCooldown(TimeSpan retryAfter, DateTimeOffset? retryAt) => new(
        TypedResults.Problem(
            statusCode: StatusCodes.Status429TooManyRequests,
            title: "Too Many Requests",
            detail: VerificationResendCooldownDetail,
            type: VerificationResendCooldownType,
            extensions: RetryAtExtension(retryAt)),
        retryAfter);

    /// <summary>A resend beyond the hourly cap: <c>429</c> with <c>Retry-After</c> and <c>retryAt</c> (UTC).</summary>
    public static ProblemWithRetryAfter VerificationResendHourlyLimit(TimeSpan retryAfter, DateTimeOffset? retryAt) => new(
        TypedResults.Problem(
            statusCode: StatusCodes.Status429TooManyRequests,
            title: "Too Many Requests",
            detail: VerificationResendHourlyLimitDetail,
            type: VerificationResendHourlyLimitType,
            extensions: RetryAtExtension(retryAt)),
        retryAfter);

    /// <summary>The shared send budget is used up or the mail provider failed: <c>503</c> with <c>Retry-After</c>.</summary>
    public static ProblemWithRetryAfter VerificationEmailUnavailable() => new(
        TypedResults.Problem(
            statusCode: StatusCodes.Status503ServiceUnavailable,
            title: "Service Unavailable",
            detail: VerificationEmailUnavailableDetail,
            type: VerificationEmailUnavailableType),
        VerificationEmailRetryAfter);

    private static Dictionary<string, object?>? RetryAtExtension(DateTimeOffset? retryAt) =>
        retryAt is { } at ? new Dictionary<string, object?> { ["retryAt"] = at.ToUniversalTime() } : null;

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
