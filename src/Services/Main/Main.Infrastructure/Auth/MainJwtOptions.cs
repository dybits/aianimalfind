using Microsoft.Extensions.Options;

namespace Main.Infrastructure.Auth;

/// <summary>
/// What Main requires of an access token issued by Auth (<c>Jwt</c> section, ADR-0012 section 1). The signing keys are not
/// configuration: they come from Auth's JWKS document. Contains no secret.
/// </summary>
public sealed class MainJwtOptions
{
    public const string SectionName = "Jwt";
    public const string IssuerKey = SectionName + ":Issuer";
    public const string AudienceKey = SectionName + ":Audience";
    public const string ClockSkewKey = SectionName + ":ClockSkew";
    public const string InternalAudienceKey = SectionName + ":InternalAudience";
    public const string InternalCallerKey = SectionName + ":InternalCaller";

    /// <summary>The expected <c>iss</c> of the token: the issuer URL of Auth.</summary>
    public string? Issuer { get; set; }

    /// <summary>The expected <c>aud</c> of the token (<c>aianimalfind-api</c>).</summary>
    public string? Audience { get; set; }

    /// <summary>The tolerated clock difference between Auth and Main.</summary>
    public TimeSpan ClockSkew { get; set; } = TimeSpan.FromMinutes(1);

    /// <summary>
    /// The expected <c>aud</c> of the service tokens Auth sends to Main's internal routes (<c>aianimalfind-main-internal</c>, FEAT-010).
    /// It must differ from <see cref="Audience"/>, so a user token cannot be used on an internal route.
    /// </summary>
    public string? InternalAudience { get; set; }

    /// <summary>The <c>sub</c> a service token must carry to call an internal route (<c>service:auth</c>).</summary>
    public string? InternalCaller { get; set; }
}

/// <summary>Validates <see cref="MainJwtOptions"/>. Messages name only the configuration key, never its value.</summary>
public sealed class MainJwtOptionsValidator : IValidateOptions<MainJwtOptions>
{
    public ValidateOptionsResult Validate(string? name, MainJwtOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var failures = new List<string>();

        if (string.IsNullOrWhiteSpace(options.Issuer))
        {
            failures.Add($"{MainJwtOptions.IssuerKey} is required.");
        }
        else if (!Uri.TryCreate(options.Issuer, UriKind.Absolute, out var issuer) || issuer.Scheme != Uri.UriSchemeHttps)
        {
            failures.Add($"{MainJwtOptions.IssuerKey} must be an absolute https URL.");
        }

        if (string.IsNullOrWhiteSpace(options.Audience))
        {
            failures.Add($"{MainJwtOptions.AudienceKey} is required.");
        }

        if (string.IsNullOrWhiteSpace(options.InternalAudience))
        {
            failures.Add($"{MainJwtOptions.InternalAudienceKey} is required.");
        }
        else if (string.Equals(options.InternalAudience, options.Audience, StringComparison.Ordinal))
        {
            failures.Add($"{MainJwtOptions.InternalAudienceKey} must differ from {MainJwtOptions.AudienceKey}.");
        }

        if (string.IsNullOrWhiteSpace(options.InternalCaller))
        {
            failures.Add($"{MainJwtOptions.InternalCallerKey} is required.");
        }

        if (options.ClockSkew < TimeSpan.Zero || options.ClockSkew > TimeSpan.FromMinutes(5))
        {
            failures.Add($"{MainJwtOptions.ClockSkewKey} must be between 0 and 5 minutes.");
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }
}
