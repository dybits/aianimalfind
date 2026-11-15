using Microsoft.Extensions.Options;

namespace Gateway.Api.Hosting;

/// <summary>
/// Rate limits of the gateway (in-memory, per instance, sliding windows per client IP), bound from the <c>RateLimiting</c> section.
/// They are the coarse outer bound for one address; the finer limits per endpoint and per caller stay in the services.
/// </summary>
internal sealed class GatewayRateLimitingOptions
{
    public const string SectionName = "RateLimiting";

    /// <summary>Every route of the Main service: 1200 requests per minute per client IP (a gallery page loads many photos).</summary>
    public GatewayRateLimitRule General { get; set; } = new() { PermitLimit = 1200, Window = TimeSpan.FromMinutes(1), Segments = 6 };

    /// <summary>Every route of the Auth service (sign-in, registration, tokens): 300 requests per minute per client IP.</summary>
    public GatewayRateLimitRule Auth { get; set; } = new() { PermitLimit = 300, Window = TimeSpan.FromMinutes(1), Segments = 6 };
}

/// <summary>One sliding-window rule.</summary>
internal sealed class GatewayRateLimitRule
{
    /// <summary>Requests allowed per window.</summary>
    public int PermitLimit { get; set; }

    /// <summary>The window length.</summary>
    public TimeSpan Window { get; set; }

    /// <summary>Segments the window is divided into.</summary>
    public int Segments { get; set; }
}

/// <summary>Validates <see cref="GatewayRateLimitingOptions"/>. The messages name the key only, never a value.</summary>
internal sealed class GatewayRateLimitingOptionsValidator : IValidateOptions<GatewayRateLimitingOptions>
{
    public ValidateOptionsResult Validate(string? name, GatewayRateLimitingOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var failures = new List<string>();
        Check(nameof(GatewayRateLimitingOptions.General), options.General, failures);
        Check(nameof(GatewayRateLimitingOptions.Auth), options.Auth, failures);

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }

    private static void Check(string ruleName, GatewayRateLimitRule? rule, List<string> failures)
    {
        var key = $"{GatewayRateLimitingOptions.SectionName}:{ruleName}";
        if (rule is null)
        {
            failures.Add($"{key} is required.");
            return;
        }

        if (rule.PermitLimit < 1)
        {
            failures.Add($"{key}:PermitLimit must be at least 1.");
        }

        if (rule.Window < TimeSpan.FromSeconds(1) || rule.Window > TimeSpan.FromHours(24))
        {
            failures.Add($"{key}:Window must be between 1 second and 24 hours.");
        }

        if (rule.Segments is < 1 or > 60)
        {
            failures.Add($"{key}:Segments must be between 1 and 60.");
        }
    }
}
