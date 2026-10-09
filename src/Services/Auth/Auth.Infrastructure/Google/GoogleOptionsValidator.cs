using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;

namespace Auth.Infrastructure.Google;

/// <summary>
/// Fails application start when Google sign-in is enabled but its settings are missing or invalid. When it is disabled
/// nothing is required and nothing is checked. A failure message names the configuration key only, never a value.
/// </summary>
public sealed partial class GoogleOptionsValidator : IValidateOptions<GoogleOptions>
{
    /// <summary>The shape of a Google OAuth client ID.</summary>
    [GeneratedRegex(@"^[0-9]+-[a-z0-9]+\.apps\.googleusercontent\.com\z", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 250)]
    internal static partial Regex ClientIdPattern();

    /// <summary>True when the text has the shape of a Google OAuth client ID.</summary>
    public static bool IsValidClientId(string? clientId) =>
        !string.IsNullOrEmpty(clientId) && clientId.Length <= 256 && ClientIdPattern().IsMatch(clientId);

    public ValidateOptionsResult Validate(string? name, GoogleOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        if (!options.Enabled)
        {
            return ValidateOptionsResult.Success;
        }

        var failures = new List<string>();

        if (string.IsNullOrWhiteSpace(options.ClientId))
        {
            failures.Add(
                $"Missing required configuration '{GoogleOptions.ClientIdKey}' (Google sign-in is enabled). " +
                $"Set it to the OAuth client ID of the Google Cloud project, or set '{GoogleOptions.EnabledKey}' to false; see README \"Google sign-in\".");
        }
        else if (!IsValidClientId(options.ClientId))
        {
            failures.Add($"Configuration '{GoogleOptions.ClientIdKey}' must be a Google OAuth client ID of the form <digits>-<id>.apps.googleusercontent.com.");
        }

        if (options.MaxTokenAge < GoogleOptions.MinimumMaxTokenAge || options.MaxTokenAge > GoogleOptions.MaximumMaxTokenAge)
        {
            failures.Add($"Configuration '{GoogleOptions.MaxTokenAgeKey}' must be between 00:01:00 and 00:10:00.");
        }

        if (options.ClockSkew < TimeSpan.Zero || options.ClockSkew > GoogleOptions.MaximumClockSkew)
        {
            failures.Add($"Configuration '{GoogleOptions.ClockSkewKey}' must be between 00:00:00 and 00:05:00.");
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }
}
