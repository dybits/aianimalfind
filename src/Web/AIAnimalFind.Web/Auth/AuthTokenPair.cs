namespace AIAnimalFind.Web.Auth;

/// <summary>
/// The tokens Auth issued for a session. Secret: they live only in the encrypted session cookie and in memory during a request.
/// <c>ToString</c> is redacted so that a token can never reach a log through string formatting.
/// </summary>
/// <param name="AccessToken">The JWT access token (Secret - never log it).</param>
/// <param name="RefreshToken">The single-use refresh token (Secret - never log it).</param>
/// <param name="ExpiresInSeconds">Seconds until the access token expires.</param>
/// <param name="RefreshTokenExpiresInSeconds">Seconds until the session ends (absolute).</param>
internal sealed record AuthTokenPair(string AccessToken, string RefreshToken, int ExpiresInSeconds, int RefreshTokenExpiresInSeconds)
{
    public override string ToString() => "AuthTokenPair { [redacted] }";
}

/// <summary>The signed-in account as Auth reports it (<c>GET /api/auth/me</c>); only what Web displays or decides on.</summary>
/// <param name="Id">The account id (never rendered).</param>
/// <param name="Email">The account email.</param>
/// <param name="Roles">The current roles.</param>
/// <param name="EmailVerified">Whether the address is verified (FEAT-013). Defaults to <see langword="false"/>: a missing member means not verified.</param>
/// <param name="AccountRemovalDueAt">
/// FEAT-040: the moment after which Auth deletes the account while its address is still not verified; <see langword="null"/> when there is none or Auth did
/// not say (an older Auth, a value that is not a date). The ticket keeps the moment, never the number of days.
/// </param>
internal sealed record AuthMe(Guid Id, string Email, IReadOnlyList<string> Roles, bool EmailVerified = false, DateTimeOffset? AccountRemovalDueAt = null);
