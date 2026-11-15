using Microsoft.Extensions.Options;

namespace Gateway.Api.Hosting;

/// <summary>
/// What the gateway requires of an access token issued by Auth (<c>Jwt</c> section): the same issuer and audience as the services
/// behind it. The signing keys are not configuration: they are read from the JWKS document of Auth. Contains no secret.
/// </summary>
internal sealed class GatewayJwtOptions
{
    public const string SectionName = "Jwt";
    public const string IssuerKey = SectionName + ":Issuer";
    public const string AudienceKey = SectionName + ":Audience";
    public const string JwksUrlKey = SectionName + ":JwksUrl";
    public const string ClockSkewKey = SectionName + ":ClockSkew";

    /// <summary>The expected <c>iss</c> of the token: the issuer URL of Auth.</summary>
    public string? Issuer { get; set; }

    /// <summary>The expected <c>aud</c> of the token (<c>aianimalfind-api</c>).</summary>
    public string? Audience { get; set; }

    /// <summary>The absolute https address of the JWKS document of Auth (<c>https://auth-host/.well-known/jwks.json</c>).</summary>
    public string? JwksUrl { get; set; }

    /// <summary>The tolerated clock difference between Auth and the gateway.</summary>
    public TimeSpan ClockSkew { get; set; } = TimeSpan.FromMinutes(1);
}

/// <summary>Validates <see cref="GatewayJwtOptions"/>. Messages name only the configuration key, never its value.</summary>
internal sealed class GatewayJwtOptionsValidator : IValidateOptions<GatewayJwtOptions>
{
    public ValidateOptionsResult Validate(string? name, GatewayJwtOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var failures = new List<string>();

        if (string.IsNullOrWhiteSpace(options.Issuer))
        {
            failures.Add($"{GatewayJwtOptions.IssuerKey} is required.");
        }
        else if (!IsHttps(options.Issuer))
        {
            failures.Add($"{GatewayJwtOptions.IssuerKey} must be an absolute https URL.");
        }

        if (string.IsNullOrWhiteSpace(options.Audience))
        {
            failures.Add($"{GatewayJwtOptions.AudienceKey} is required.");
        }

        if (string.IsNullOrWhiteSpace(options.JwksUrl))
        {
            failures.Add($"{GatewayJwtOptions.JwksUrlKey} is required.");
        }
        else if (!IsHttps(options.JwksUrl))
        {
            failures.Add($"{GatewayJwtOptions.JwksUrlKey} must be an absolute https URL without credentials, query or fragment.");
        }

        if (options.ClockSkew < TimeSpan.Zero || options.ClockSkew > TimeSpan.FromMinutes(5))
        {
            failures.Add($"{GatewayJwtOptions.ClockSkewKey} must be between 0 and 5 minutes.");
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }

    private static bool IsHttps(string value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri)
        && uri.Scheme == Uri.UriSchemeHttps
        && string.IsNullOrEmpty(uri.UserInfo)
        && string.IsNullOrEmpty(uri.Query)
        && string.IsNullOrEmpty(uri.Fragment);
}
