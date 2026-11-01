using Microsoft.Extensions.Options;

namespace Auth.Infrastructure.EmailVerification;

/// <summary>Validates <see cref="EmailVerificationOptions"/>. Messages name only the configuration key, never its value.</summary>
public sealed class EmailVerificationOptionsValidator : IValidateOptions<EmailVerificationOptions>
{
    /// <inheritdoc/>
    public ValidateOptionsResult Validate(string? name, EmailVerificationOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var failures = new List<string>();

        if (options.LinkLifetime < TimeSpan.FromMinutes(5) || options.LinkLifetime > TimeSpan.FromDays(7))
        {
            failures.Add($"{EmailVerificationOptions.LinkLifetimeKey} must be between 5 minutes and 7 days.");
        }

        if (options.Cooldown < TimeSpan.FromSeconds(1) || options.Cooldown > TimeSpan.FromHours(1))
        {
            failures.Add($"{EmailVerificationOptions.CooldownKey} must be between 1 second and 1 hour.");
        }

        if (options.MaxPerHour is < 1 or > 20)
        {
            failures.Add($"{EmailVerificationOptions.MaxPerHourKey} must be between 1 and 20.");
        }

        if (options.SendTimeout < TimeSpan.FromSeconds(1) || options.SendTimeout > TimeSpan.FromSeconds(30))
        {
            failures.Add($"{EmailVerificationOptions.SendTimeoutKey} must be between 1 and 30 seconds.");
        }

        // The cooldown and the hourly cap are counted from token rows, and issuing trims rows older than the retention: a retention
        // under one hour (the cooldown is at most one hour) would silently lift the cap.
        if (options.TokenRetention < options.LinkLifetime || options.TokenRetention < TimeSpan.FromHours(1) || options.TokenRetention > TimeSpan.FromDays(365))
        {
            failures.Add($"{EmailVerificationOptions.TokenRetentionKey} must be at least the link lifetime and one hour, and at most 365 days.");
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }
}
