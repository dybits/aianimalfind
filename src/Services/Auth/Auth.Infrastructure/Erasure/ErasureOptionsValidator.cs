using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Auth.Infrastructure.Erasure;

/// <summary>
/// Validates <see cref="ErasureOptions"/>. Messages name only the configuration key, never its value. Without a host environment
/// (a bare service collection) the environment counts as not Development, so plain http is refused.
/// </summary>
public sealed class ErasureOptionsValidator(string? userAudience, IHostEnvironment? environment = null) : IValidateOptions<ErasureOptions>
{
    private const int MaxSteps = 10;
    private static readonly TimeSpan _minLifetime = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan _maxLifetime = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan _minTimeout = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan _maxTimeout = TimeSpan.FromSeconds(30);

    public ValidateOptionsResult Validate(string? name, ErasureOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var failures = new List<string>();

        ValidateBaseUrl(options, failures);
        ValidateTokenSettings(options, failures);

        if (options.MainCallTimeout < _minTimeout || options.MainCallTimeout > _maxTimeout)
        {
            failures.Add($"{ErasureOptions.MainCallTimeoutKey} must be between 00:00:02 and 00:00:30.");
        }

        ValidateBackoff(options, failures);

        if (options.WarnAfter <= TimeSpan.Zero)
        {
            failures.Add($"{ErasureOptions.WarnAfterKey} must be positive.");
        }

        if (options.ErrorAfter <= options.WarnAfter)
        {
            failures.Add($"{ErasureOptions.ErrorAfterKey} must be greater than {ErasureOptions.WarnAfterKey}.");
        }

        if (options.ErrorAfter >= ErasureOptions.Guarantee)
        {
            failures.Add($"{ErasureOptions.ErrorAfterKey} must be less than 30 days.");
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }

    private void ValidateBaseUrl(ErasureOptions options, List<string> failures)
    {
        if (string.IsNullOrWhiteSpace(options.MainBaseUrl))
        {
            failures.Add($"Missing required configuration '{ErasureOptions.MainBaseUrlKey}'.");
            return;
        }

        var valid = Uri.TryCreate(options.MainBaseUrl, UriKind.Absolute, out var uri)
            && string.IsNullOrEmpty(uri.UserInfo)
            && string.IsNullOrEmpty(uri.Query)
            && string.IsNullOrEmpty(uri.Fragment)
            && (uri.Scheme == Uri.UriSchemeHttps
                || (uri.Scheme == Uri.UriSchemeHttp && environment?.IsDevelopment() == true && uri.IsLoopback));

        if (!valid)
        {
            failures.Add(
                $"{ErasureOptions.MainBaseUrlKey} must be an absolute https address without credentials, query or fragment " +
                "(http only for localhost in Development).");
        }
    }

    private void ValidateTokenSettings(ErasureOptions options, List<string> failures)
    {
        if (string.IsNullOrWhiteSpace(options.ServiceTokenAudience))
        {
            failures.Add($"Missing required configuration '{ErasureOptions.ServiceTokenAudienceKey}'.");
        }
        else if (string.Equals(options.ServiceTokenAudience, userAudience, StringComparison.Ordinal))
        {
            failures.Add($"{ErasureOptions.ServiceTokenAudienceKey} must differ from 'Jwt:Audience'.");
        }

        if (string.IsNullOrWhiteSpace(options.ServiceTokenSubject))
        {
            failures.Add($"Missing required configuration '{ErasureOptions.ServiceTokenSubjectKey}'.");
        }
        else if (Guid.TryParse(options.ServiceTokenSubject, out _))
        {
            // User subjects are GUIDs; a service subject that is one could equal a user (SEC-F10A-03).
            failures.Add($"{ErasureOptions.ServiceTokenSubjectKey} must not be a GUID (user subjects are GUIDs).");
        }

        if (options.ServiceTokenLifetime < _minLifetime || options.ServiceTokenLifetime > _maxLifetime)
        {
            failures.Add($"{ErasureOptions.ServiceTokenLifetimeKey} must be between 00:00:30 and 00:05:00.");
        }
    }

    private static void ValidateBackoff(ErasureOptions options, List<string> failures)
    {
        var steps = options.RetryBackoff;
        if (steps is null || steps.Length < 1 || steps.Length > MaxSteps)
        {
            failures.Add($"{ErasureOptions.RetryBackoffKey} must have between 1 and {MaxSteps} steps.");
            return;
        }

        if (steps.Any(step => step <= TimeSpan.Zero))
        {
            failures.Add($"{ErasureOptions.RetryBackoffKey} steps must be positive.");
        }

        for (var index = 1; index < steps.Length; index++)
        {
            if (steps[index] <= steps[index - 1])
            {
                failures.Add($"{ErasureOptions.RetryBackoffKey} steps must be ascending.");
                break;
            }
        }
    }
}
