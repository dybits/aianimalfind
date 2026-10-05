namespace Auth.Infrastructure.Tokens;

/// <summary>An issued access token.</summary>
/// <param name="Value">The compact JWT. Never log it.</param>
/// <param name="ExpiresInSeconds">Seconds until it expires.</param>
public sealed record AccessToken(string Value, int ExpiresInSeconds);
