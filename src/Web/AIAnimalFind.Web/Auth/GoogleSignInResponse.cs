namespace AIAnimalFind.Web.Auth;

/// <summary>
/// What <c>/account/google</c> answers: <see cref="RedirectUrl"/> (a validated in-app path) on success, otherwise a fixed
/// <see cref="Message"/> from <see cref="UiText"/> and, for a rate limit, the wait in seconds. It never holds Auth's wording,
/// <c>type</c>, trace id, a token or the request.
/// </summary>
/// <param name="RedirectUrl">The local path to go to after a successful sign-in.</param>
/// <param name="Message">The text to show.</param>
/// <param name="RetryAfterSeconds">The wait after a 429, rounded up.</param>
internal sealed record GoogleSignInResponse(string? RedirectUrl, string? Message, int? RetryAfterSeconds)
{
    public static GoogleSignInResponse Redirect(string redirectUrl) => new(redirectUrl, null, null);

    public static GoogleSignInResponse Error(string message, TimeSpan? retryAfter = null) =>
        new(null, message, retryAfter is { } wait ? (int)Math.Ceiling(wait.TotalSeconds) : null);
}
