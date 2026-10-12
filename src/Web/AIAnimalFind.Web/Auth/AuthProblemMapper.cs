namespace AIAnimalFind.Web.Auth;

/// <summary>
/// Turns an Auth answer into the one fixed message of the error table (design section 3.4, US-7). Pure: it sees only the status,
/// the field names and messages of a 400, and the wait of a 429, never a body, a <c>type</c> or a trace id, so none of
/// Auth's text can reach the page.
/// </summary>
internal static class AuthProblemMapper
{
    // Auth's own field messages (Auth.Infrastructure PasswordRules and the validators). Used only to pick Web's matching text.
    private const string AuthEmailRequired = "Email is required.";
    private const string AuthEmailTooLong = "Email must be at most 254 characters.";
    private const string AuthEmailInvalid = "Email must be a valid email address.";
    private const string AuthPasswordRequired = "Password is required.";
    private const string AuthPasswordTooShort = "Password must be at least 10 characters.";
    private const string AuthPasswordTooLong = "Password must be at most 128 characters.";
    private const string AuthPasswordNeedsLetter = "Password must contain at least one letter.";
    private const string AuthPasswordNeedsDigit = "Password must contain at least one digit.";
    private const string AuthPasswordSameAsEmail = "Password must not be the same as the email address.";

    /// <summary>Maps one failed Auth call.</summary>
    /// <param name="flow">The flow the call belonged to.</param>
    /// <param name="statusCode">The HTTP status, or <see langword="null"/> when Auth did not answer (timeout, no connection).</param>
    /// <param name="fieldErrors">The <c>errors</c> of a 400 (field name to messages), or <see langword="null"/>.</param>
    /// <param name="retryAfter">The parsed <c>Retry-After</c> of a 429, or <see langword="null"/>.</param>
    /// <param name="googleEmailNotVerified">Only for a Google 401: Auth said the Google email address is not verified.</param>
    public static AuthFailure Map(
        AuthFlow flow,
        int? statusCode,
        IReadOnlyDictionary<string, string[]>? fieldErrors = null,
        TimeSpan? retryAfter = null,
        bool googleEmailNotVerified = false)
    {
        return statusCode switch
        {
            400 => MapBadRequest(fieldErrors),
            401 when flow == AuthFlow.Login => AuthFailure.OfSummary(AuthFailureKind.InvalidCredentials, UiText.InvalidCredentials),
            401 when flow == AuthFlow.Google && googleEmailNotVerified => AuthFailure.OfSummary(AuthFailureKind.GoogleUnverified, UiText.GoogleEmailNotVerified),
            401 when flow == AuthFlow.Google => AuthFailure.OfSummary(AuthFailureKind.GoogleRejected, UiText.GoogleFailed),
            404 when flow == AuthFlow.Google => AuthFailure.OfSummary(AuthFailureKind.GoogleDisabled, UiText.GoogleNotAvailable),
            409 when flow == AuthFlow.Register => AuthFailure.OfSummary(AuthFailureKind.Conflict, UiText.AccountExists),
            409 when flow == AuthFlow.Google => AuthFailure.OfSummary(AuthFailureKind.Conflict, UiText.GoogleConflict),
            503 when flow == AuthFlow.Google => AuthFailure.OfSummary(AuthFailureKind.GoogleUnavailable, UiText.GoogleUnavailable),
            413 or 415 => AuthFailure.OfSummary(AuthFailureKind.Validation, UiText.ReloadAndTryAgain),
            429 => MapThrottled(flow, retryAfter),
            _ => AuthFailure.OfSummary(AuthFailureKind.Unavailable, UiText.Unavailable),
        };
    }

    private static AuthFailure MapBadRequest(IReadOnlyDictionary<string, string[]>? fieldErrors)
    {
        var mapped = new Dictionary<string, string>();
        var unknownField = false;

        foreach (var (field, messages) in fieldErrors ?? new Dictionary<string, string[]>())
        {
            if (string.Equals(field, AuthFailure.EmailField, StringComparison.Ordinal))
            {
                mapped[AuthFailure.EmailField] = EmailMessage(messages);
            }
            else if (string.Equals(field, AuthFailure.PasswordField, StringComparison.Ordinal))
            {
                mapped[AuthFailure.PasswordField] = PasswordMessage(messages);
            }
            else
            {
                unknownField = true;
            }
        }

        if (mapped.Count == 0)
        {
            return AuthFailure.OfSummary(AuthFailureKind.Validation, UiText.BadRequest);
        }

        return new AuthFailure(AuthFailureKind.Validation, unknownField ? UiText.BadRequest : null, mapped);
    }

    private static AuthFailure MapThrottled(AuthFlow flow, TimeSpan? retryAfter)
    {
        if (retryAfter is not { } wait)
        {
            return AuthFailure.OfSummary(AuthFailureKind.Throttled, UiText.ThrottledWithoutWait);
        }

        var text = RetryAfter.Describe(wait);
        var summary = flow == AuthFlow.Register ? UiText.SignUpThrottled(text) : UiText.Throttled(text);
        return AuthFailure.OfSummary(AuthFailureKind.Throttled, summary, wait);
    }

    private static string EmailMessage(string[] messages) => messages.FirstOrDefault() switch
    {
        AuthEmailRequired => UiText.EmailRequired,
        AuthEmailTooLong => UiText.EmailTooLong,
        AuthEmailInvalid => UiText.EmailInvalid,
        _ => UiText.EmailInvalid,
    };

    private static string PasswordMessage(string[] messages) => messages.FirstOrDefault() switch
    {
        AuthPasswordRequired => UiText.PasswordRequired,
        AuthPasswordTooShort => UiText.PasswordTooShort,
        AuthPasswordTooLong => UiText.PasswordTooLong,
        AuthPasswordNeedsLetter => UiText.PasswordNeedsLetter,
        AuthPasswordNeedsDigit => UiText.PasswordNeedsDigit,
        AuthPasswordSameAsEmail => UiText.PasswordSameAsEmail,
        _ => UiText.PasswordInvalid,
    };
}
