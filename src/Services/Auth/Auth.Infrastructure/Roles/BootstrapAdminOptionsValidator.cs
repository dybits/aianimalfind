using Auth.Infrastructure.Identity;
using Microsoft.Extensions.Options;

namespace Auth.Infrastructure.Roles;

/// <summary>
/// Checks the bootstrap email when one is set: one address of at most 254 characters with exactly one <c>@</c>, a local part and a
/// domain, and no invisible or control characters. A failure names only the configuration key, never the value (it is personal data).
/// </summary>
public sealed class BootstrapAdminOptionsValidator : IValidateOptions<BootstrapAdminOptions>
{
    internal const string Failure =
        BootstrapAdminOptions.ConfigurationKey + " is invalid: it must be a single email address of at most 254 characters, or empty to turn the bootstrap off.";

    public ValidateOptionsResult Validate(string? name, BootstrapAdminOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var normalized = options.NormalizedEmail;
        return normalized is null || IsValid(normalized) ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(Failure);
    }

    private static bool IsValid(string normalized)
    {
        var at = normalized.IndexOf('@', StringComparison.Ordinal);
        return normalized.Length <= EmailNormalizer.MaxLength
            && at > 0
            && at == normalized.LastIndexOf('@')
            && at < normalized.Length - 1
            && !EmailNormalizer.ContainsInvisibleOrControlCharacters(normalized);
    }
}
