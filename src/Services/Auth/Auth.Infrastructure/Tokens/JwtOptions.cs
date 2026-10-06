using System.ComponentModel.DataAnnotations;
using Auth.Infrastructure.Options;

namespace Auth.Infrastructure.Tokens;

/// <summary>JWT access-token settings, bound from the <c>Jwt</c> configuration section (ADR-0005).</summary>
public sealed class JwtOptions
{
    /// <summary>The configuration section name.</summary>
    public const string SectionName = "Jwt";

    /// <summary>The configuration key of the active private signing key (a secret).</summary>
    public const string PrivateKeyPemKey = "Jwt:SigningKey:PrivateKeyPem";

    /// <summary>The configuration key of the public keys that are still published during a key rotation.</summary>
    public const string AdditionalPublicKeysKey = "Jwt:AdditionalPublicKeysPem";

    /// <summary>The <c>iss</c> claim, for example <c>https://localhost:7101</c> locally.</summary>
    public string? Issuer { get; set; }

    /// <summary>The <c>aud</c> claim: one audience for all first-party APIs.</summary>
    public string? Audience { get; set; } = "aianimalfind-api";

    /// <summary>How long an access token is valid (1 to 60 minutes: an access token cannot be revoked, so its lifetime is capped).</summary>
    [TimeSpanRange("00:01:00", "01:00:00")]
    public TimeSpan AccessTokenLifetime { get; set; } = TimeSpan.FromMinutes(15);

    /// <summary>The largest accepted <see cref="ClockSkew"/>: a larger value would silently stretch every token's lifetime.</summary>
    public static readonly TimeSpan MaxClockSkew = TimeSpan.FromMinutes(5);

    /// <summary>Tolerance for clock differences when a token is validated (0 to 5 minutes).</summary>
    public TimeSpan ClockSkew { get; set; } = TimeSpan.FromMinutes(1);

    /// <summary>The active signing key.</summary>
    [Required]
    public SigningKeyOptions SigningKey { get; set; } = new();

    /// <summary>Public PEM keys that stay published (and valid for verification) while a key rotation is in progress.</summary>
    public IList<string> AdditionalPublicKeysPem { get; set; } = [];
}

/// <summary>The active signing key settings.</summary>
public sealed class SigningKeyOptions
{
    /// <summary>The RSA private key as a PKCS#8 PEM. Secret — Azure Key Vault (<c>Jwt--SigningKey--PrivateKeyPem</c>). Never log it.</summary>
    public string? PrivateKeyPem { get; set; }
}
