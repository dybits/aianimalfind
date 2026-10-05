namespace Auth.Api.Features.Register;

/// <summary>Registration request. Only email and password are accepted; any other member (for example a role) is ignored.</summary>
/// <param name="Email">The email address. Trimmed and stored in lower case; at most 254 characters. Example: anna.k@example.com</param>
/// <param name="Password">The password: 10-128 characters with at least one letter and one digit, not equal to the email. Example: Sunny-Meadow-42</param>
public sealed record RegisterRequest(string? Email, string? Password);
