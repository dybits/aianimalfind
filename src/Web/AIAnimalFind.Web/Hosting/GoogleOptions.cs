using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;

namespace AIAnimalFind.Web.Hosting;

/// <summary>
/// Google sign-in in the browser (<c>Authentication:Google</c> section). Public configuration only: the OAuth client ID is
/// not a secret (it is sent to every visitor's browser) and is the same value as in Auth. Web holds no Google client secret.
/// </summary>
internal sealed class GoogleOptions
{
    public const string SectionName = "Authentication:Google";
    public const string EnabledKey = SectionName + ":Enabled";
    public const string ClientIdKey = SectionName + ":ClientId";

    /// <summary>Switches the Google button, the <c>/account/google</c> endpoint and the Google part of the CSP on.</summary>
    public bool Enabled { get; set; }

    /// <summary>The public OAuth client ID of the Google Cloud project (<c>&lt;digits&gt;-&lt;id&gt;.apps.googleusercontent.com</c>). Required when enabled.</summary>
    public string? ClientId { get; set; }
}

/// <summary>Validates <see cref="GoogleOptions"/>. Messages name only the configuration key, never its value.</summary>
internal sealed partial class GoogleOptionsValidator : IValidateOptions<GoogleOptions>
{
    internal const int MaxClientIdLength = 256;

    // The same shape Auth accepts (Auth.Infrastructure GoogleOptionsValidator).
    [GeneratedRegex(@"^[0-9]+-[a-z0-9]+\.apps\.googleusercontent\.com\z", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 250)]
    private static partial Regex ClientIdPattern();

    public ValidateOptionsResult Validate(string? name, GoogleOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        if (!options.Enabled)
        {
            return ValidateOptionsResult.Success;
        }

        if (string.IsNullOrWhiteSpace(options.ClientId))
        {
            return ValidateOptionsResult.Fail($"{GoogleOptions.ClientIdKey} is required when {GoogleOptions.EnabledKey} is true.");
        }

        if (options.ClientId.Length > MaxClientIdLength || !ClientIdPattern().IsMatch(options.ClientId))
        {
            return ValidateOptionsResult.Fail($"{GoogleOptions.ClientIdKey} must be a Google OAuth client ID of the form <digits>-<id>.apps.googleusercontent.com.");
        }

        return ValidateOptionsResult.Success;
    }
}
