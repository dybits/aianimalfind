namespace AIAnimalFind.Web.Auth;

/// <summary>
/// Every user-facing message of the sign-in flows in one place (the wording approved in the FEAT-004 story, US-1 to US-7).
/// Nothing here comes from Auth: Auth's texts, types and trace ids are never rendered (US-7).
/// </summary>
internal static class UiText
{
    // US-1 field messages (Web validates first, with the same rules as Auth).
    public const string EmailRequired = "Enter your email address.";
    public const string EmailInvalid = "Enter a valid email address.";
    public const string EmailTooLong = "Email must be at most 254 characters.";
    public const string PasswordRequired = "Enter your password.";
    public const string PasswordTooShort = "Password must be at least 10 characters.";
    public const string PasswordNeedsDigit = "Password needs at least one digit.";
    public const string PasswordNeedsLetter = "Password needs at least one letter.";
    public const string PasswordTooLong = "Password must be at most 128 characters.";
    public const string PasswordSameAsEmail = "Password must not be the same as your email.";

    /// <summary>Shown next to the password field of the registration form before anything is submitted.</summary>
    public const string PasswordRules = "10 to 128 characters, at least one letter and one digit, must not be the same as your email";

    /// <summary>Used when Auth rejects the password with a text Web does not know.</summary>
    public const string PasswordInvalid = "Enter a valid password.";

    // Error pages (US-7).
    public const string UnexpectedError = "Something went wrong. Please reload the page.";
    public const string PageNotFound = "Page not found";

    // Notices.
    public const string SessionEnded = "Your session has ended. Please sign in again.";
    public const string GoogleHint = "Signed up with Google? Use the Google button instead.";
    public const string CanRetryNow = "You can try again now.";
    public const string SignedOutLocally = "You were signed out on this device.";
    public const string ListingsComingSoon = "Listings are coming soon.";
    public const string AdminComingSoon = "User and role management is coming soon.";
    public const string AccessDenied = "Access denied";

    // US-3 Google sign-in.

    /// <summary>
    /// The static note under the Google button on /login and /register (Gate 2 Q1 a, 2026-10-12): Auth does not say whether a
    /// sign-in linked an existing account, so the person is told before the click. Wrong once a password can be kept next to
    /// Google (planned PR C): change this one constant and its test row.
    /// </summary>
    public const string GoogleLinkNote = "If you already have a password account with this Gmail address, signing in with Google links it and your password stops working.";

    public const string GoogleNotAvailable = "Google sign-in is not available right now.";
    public const string GoogleEmailNotVerified = "Google says your email address is not verified. Verify it with Google and try again.";
    public const string GoogleFailed = "Google sign-in failed. Please try again.";
    public const string GoogleConflict = "We could not sign you in with this Google account. Try again, or contact support if it keeps happening.";
    public const string GoogleUnavailable = "Google sign-in is temporarily unavailable. You can still sign in with your email and password.";

    // US-2 / US-7 summaries.
    public const string InvalidCredentials = "Invalid email or password.";
    public const string AccountExists = "An account with this email already exists.";
    public const string AccountCreatedPleaseSignIn = "Your account was created. Please sign in.";
    public const string BadRequest = "We could not read your request. Please try again.";
    public const string ReloadAndTryAgain = "Something went wrong. Please reload the page and try again.";
    public const string Unavailable = "Sign-in is temporarily unavailable. Please try again in a moment.";
    public const string ThrottledWithoutWait = "Too many attempts. Please wait a minute and try again.";

    /// <summary>Announced politely when the countdown after a 429 starts ("You can try again in 45 seconds.").</summary>
    public static string CanRetryIn(string wait) => $"You can try again in {wait}.";

    /// <summary>The 429 message of the registration form with the wait written out ("30 minutes").</summary>
    public static string SignUpThrottled(string wait) => $"Too many sign-up attempts. Try again in {wait}.";

    /// <summary>The 429 message of the sign-in forms with the wait written out ("45 seconds").</summary>
    public static string Throttled(string wait) => $"Too many attempts. Try again in {wait}.";
}
