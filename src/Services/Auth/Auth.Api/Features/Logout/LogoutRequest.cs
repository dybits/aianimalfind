namespace Auth.Api.Features.Logout;

/// <summary>Ends the session of a refresh token.</summary>
/// <param name="RefreshToken">The refresh token to revoke. Example: paste-the-refresh-token-from-the-login-response</param>
public sealed record LogoutRequest(string? RefreshToken);
