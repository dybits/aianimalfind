using System.Text.Json.Serialization;
using Auth.Infrastructure.Tokens;

namespace Auth.Api.Features.Login;

/// <summary>
/// The tokens issued by login and refresh (OAuth 2.0 style member names). Sent with <c>Cache-Control: no-store</c>.
/// </summary>
/// <param name="AccessToken">The JWT access token. Send it as <c>Authorization: Bearer ...</c>.</param>
/// <param name="TokenType">Always <c>Bearer</c>.</param>
/// <param name="ExpiresIn">Seconds until the access token expires (900 = 15 minutes).</param>
/// <param name="RefreshToken">The single-use refresh token. Serialise refresh calls: using it twice ends the session.</param>
/// <param name="RefreshTokenExpiresIn">Seconds until the session expires (absolute, 14 days after login).</param>
public sealed record TokenResponse(
    [property: JsonPropertyName("access_token")] string AccessToken,
    [property: JsonPropertyName("token_type")] string TokenType,
    [property: JsonPropertyName("expires_in")] int ExpiresIn,
    [property: JsonPropertyName("refresh_token")] string RefreshToken,
    [property: JsonPropertyName("refresh_token_expires_in")] int RefreshTokenExpiresIn)
{
    internal const string Bearer = "Bearer";

    internal static TokenResponse From(AccessToken access, IssuedRefreshToken refresh) => new(
        access.Value,
        Bearer,
        access.ExpiresInSeconds,
        refresh.Token,
        (int)Math.Max(0, Math.Floor(refresh.ExpiresIn.TotalSeconds)));
}
