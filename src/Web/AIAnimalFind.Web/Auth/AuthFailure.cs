namespace AIAnimalFind.Web.Auth;

/// <summary>The kind of a failed sign-in step; also the category of the 7102 log event.</summary>
internal enum AuthFailureKind
{
    /// <summary>Input rejected (by Web's check or by Auth's 400): field messages and/or a summary.</summary>
    Validation,

    /// <summary>Auth answered 401 to a password sign-in.</summary>
    InvalidCredentials,

    /// <summary>The email is already registered (409).</summary>
    Conflict,

    /// <summary>Auth answered 429.</summary>
    Throttled,

    /// <summary>Auth did not answer, answered 5xx or something unexpected.</summary>
    Unavailable,

    /// <summary>Google sign-in: the proof was refused (401).</summary>
    GoogleRejected,

    /// <summary>Google sign-in: Google says the email address is not verified (401).</summary>
    GoogleUnverified,

    /// <summary>Google sign-in is switched off at Auth (404).</summary>
    GoogleDisabled,

    /// <summary>Google sign-in is temporarily unavailable at Auth (503); the password form still works.</summary>
    GoogleUnavailable,
}

/// <summary>
/// What the page shows after a failed step: fixed texts only. It never carries Auth's wording, type, trace id, a token or a
/// password.
/// </summary>
/// <param name="Kind">The category.</param>
/// <param name="Summary">The message above the form, or <see langword="null"/> when only field messages exist.</param>
/// <param name="FieldErrors">Field name (<c>email</c> or <c>password</c>) to message.</param>
/// <param name="RetryAfter">The wait for a throttled attempt, or <see langword="null"/> when Auth gave none.</param>
internal sealed record AuthFailure(
    AuthFailureKind Kind,
    string? Summary,
    IReadOnlyDictionary<string, string> FieldErrors,
    TimeSpan? RetryAfter = null)
{
    public const string EmailField = "email";
    public const string PasswordField = "password";

    /// <summary>The second password field of the registration form (Web only: Auth never sees it).</summary>
    public const string PasswordConfirmField = "passwordConfirm";

    internal static readonly IReadOnlyDictionary<string, string> NoFieldErrors = new Dictionary<string, string>();

    /// <summary>A failure that only has a summary.</summary>
    public static AuthFailure OfSummary(AuthFailureKind kind, string summary, TimeSpan? retryAfter = null) =>
        new(kind, summary, NoFieldErrors, retryAfter);

    /// <summary>A validation failure that only has field messages.</summary>
    public static AuthFailure OfFields(IReadOnlyDictionary<string, string> fieldErrors) =>
        new(AuthFailureKind.Validation, null, fieldErrors);
}
