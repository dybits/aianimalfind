namespace Auth.Api.Features.Login;

/// <summary>Login request.</summary>
/// <param name="Email">The account email. Case-insensitive. Example: anna.k@example.com</param>
/// <param name="Password">The account password (at most 128 characters). Example: Sunny-Meadow-42</param>
public sealed record LoginRequest(string? Email, string? Password);
