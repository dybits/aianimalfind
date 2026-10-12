using System.Text.Json.Serialization;

namespace AIAnimalFind.Web.Auth;

// The Auth wire contracts, re-declared here on purpose: Web references no Auth project (US-8). Only what Web reads or writes.

internal sealed record CredentialsWire(string Email, string Password)
{
    // Secret: the password must never reach a log through string formatting.
    public override string ToString() => "[redacted]";
}

internal sealed record GoogleSignInWire(string IdToken, string NonceVerifier)
{
    // Secret: neither the ID token nor the nonce verifier may reach a log through string formatting.
    public override string ToString() => "[redacted]";
}

internal sealed record RefreshTokenWire(string RefreshToken)
{
    // Secret: the refresh token must never reach a log through string formatting.
    public override string ToString() => "[redacted]";
}

internal sealed class TokenWire
{
    [JsonPropertyName("access_token")]
    public string? AccessToken { get; init; }

    [JsonPropertyName("refresh_token")]
    public string? RefreshToken { get; init; }

    [JsonPropertyName("expires_in")]
    public int ExpiresIn { get; init; }

    [JsonPropertyName("refresh_token_expires_in")]
    public int RefreshTokenExpiresIn { get; init; }
}

internal sealed class MeWire
{
    public Guid Id { get; init; }

    public string? Email { get; init; }

    public List<string?>? Roles { get; init; }
}

internal sealed class ProblemWire
{
    public Dictionary<string, string[]?>? Errors { get; init; }

    public string? Detail { get; init; }

    public string? TraceId { get; init; }
}
