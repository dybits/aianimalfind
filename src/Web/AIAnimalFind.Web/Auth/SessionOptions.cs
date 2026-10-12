using Microsoft.Extensions.Options;

namespace AIAnimalFind.Web.Auth;

/// <summary>Session and token refresh timing (<c>Session</c> section). Contains no secret.</summary>
internal sealed class SessionOptions
{
    public const string SectionName = "Session";
    public const string RefreshBeforeExpiryKey = SectionName + ":RefreshBeforeExpiry";
    public const string RefreshResultCacheDurationKey = SectionName + ":RefreshResultCacheDuration";
    public const string RefreshFailureBackoffKey = SectionName + ":RefreshFailureBackoff";

    /// <summary>The access token is refreshed when it expires within this time.</summary>
    public TimeSpan RefreshBeforeExpiry { get; set; } = TimeSpan.FromMinutes(1);

    /// <summary>How long the result of a refresh is kept so that parallel requests with the same old refresh token get the same new pair.</summary>
    public TimeSpan RefreshResultCacheDuration { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>After a transient refresh failure no new refresh is tried for this long.</summary>
    public TimeSpan RefreshFailureBackoff { get; set; } = TimeSpan.FromSeconds(30);
}

/// <summary>Validates <see cref="SessionOptions"/>. Messages name only the configuration key, never its value.</summary>
internal sealed class SessionOptionsValidator : IValidateOptions<SessionOptions>
{
    public ValidateOptionsResult Validate(string? name, SessionOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var failures = new List<string>();

        if (options.RefreshBeforeExpiry < TimeSpan.Zero || options.RefreshBeforeExpiry > TimeSpan.FromMinutes(5))
        {
            failures.Add($"{SessionOptions.RefreshBeforeExpiryKey} must be between 0 and 5 minutes.");
        }

        if (options.RefreshResultCacheDuration < TimeSpan.FromSeconds(5) || options.RefreshResultCacheDuration > TimeSpan.FromSeconds(60))
        {
            failures.Add($"{SessionOptions.RefreshResultCacheDurationKey} must be between 5 and 60 seconds.");
        }

        if (options.RefreshFailureBackoff < TimeSpan.FromSeconds(5) || options.RefreshFailureBackoff > TimeSpan.FromSeconds(300))
        {
            failures.Add($"{SessionOptions.RefreshFailureBackoffKey} must be between 5 and 300 seconds.");
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }
}
