namespace Auth.Api.Features.Refresh;

/// <summary>Exchange a refresh token for a new token pair.</summary>
/// <param name="RefreshToken">The refresh token from the last login or refresh response. Single use. Example: paste-the-refresh-token-from-the-login-response</param>
public sealed record RefreshRequest(string? RefreshToken);
