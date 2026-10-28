using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace AIAnimalFind.Email;

/// <summary>
/// Validates <see cref="EmailSenderOptions"/> at start-up (ADR-0023): <c>Pickup</c> only in Development, an ACS endpoint that cannot be
/// pointed at another host or carry a credential, a plain sender address and a public https origin. Messages name only the
/// configuration key, never its value.
/// </summary>
public sealed class EmailSenderOptionsValidator(IHostEnvironment environment) : IValidateOptions<EmailSenderOptions>
{
    /// <summary>The DNS suffix every ACS endpoint has.</summary>
    internal const string AcsHostSuffix = ".communication.azure.com";

    /// <inheritdoc/>
    public ValidateOptionsResult Validate(string? name, EmailSenderOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var failures = new List<string>();
        var isDevelopment = environment.IsDevelopment();

        switch (options.ParsedProvider)
        {
            case null when string.IsNullOrWhiteSpace(options.Provider):
                failures.Add($"{EmailSenderOptions.ProviderKey} is required (Acs or Pickup).");
                break;

            case null:
                failures.Add($"{EmailSenderOptions.ProviderKey} must be Acs or Pickup.");
                break;

            case EmailProvider.Pickup:
                if (!isDevelopment)
                {
                    failures.Add($"{EmailSenderOptions.ProviderKey} must be Acs outside Development.");
                }

                ValidatePickupDirectory(options, failures);
                break;

            case EmailProvider.Acs:
                ValidateAcsEndpoint(options, failures);
                break;
        }

        if (options.PermanentFailureCodes is { } codes
            && codes.Any(code => string.IsNullOrWhiteSpace(code) || code.Length > EmailSendResult.MaxCodeLength || !code.All(char.IsAsciiLetterOrDigit)))
        {
            failures.Add($"{EmailSenderOptions.PermanentFailureCodesKey} must contain short codes of letters and digits only.");
        }

        ValidateSenderAddress(options, failures);
        ValidateDisplayName(options, failures);
        ValidateWebBaseUrl(options, isDevelopment, failures);

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }

    private static void ValidateAcsEndpoint(EmailSenderOptions options, List<string> failures)
    {
        if (string.IsNullOrWhiteSpace(options.AcsEndpoint))
        {
            failures.Add($"{EmailSenderOptions.AcsEndpointKey} is required.");
            return;
        }

        if (!Uri.TryCreate(options.AcsEndpoint.Trim(), UriKind.Absolute, out var uri)
            || uri.Scheme != Uri.UriSchemeHttps
            || uri.UserInfo.Length > 0
            || uri.Query.Length > 0
            || uri.Fragment.Length > 0
            || uri.AbsolutePath != "/"
            || !uri.IsDefaultPort
            || !IsAcsHost(uri.IdnHost))
        {
            failures.Add(
                $"{EmailSenderOptions.AcsEndpointKey} must be an https address of the form https://<name>{AcsHostSuffix}, without port, path, query or credentials.");
        }
    }

    private static bool IsAcsHost(string host) =>
        host.Length > AcsHostSuffix.Length
        && host.EndsWith(AcsHostSuffix, StringComparison.OrdinalIgnoreCase)
        && host[..^AcsHostSuffix.Length].All(character => char.IsAsciiLetterOrDigit(character) || character is '-' or '.');

    private static void ValidatePickupDirectory(EmailSenderOptions options, List<string> failures)
    {
        if (options.PickupDirectory is { } directory
            && (string.IsNullOrWhiteSpace(directory) || !Path.IsPathFullyQualified(directory) || directory.Contains('\0', StringComparison.Ordinal)))
        {
            failures.Add($"{EmailSenderOptions.PickupDirectoryKey} must be an absolute folder path when set.");
        }
    }

    private static void ValidateSenderAddress(EmailSenderOptions options, List<string> failures)
    {
        if (string.IsNullOrWhiteSpace(options.SenderAddress))
        {
            failures.Add($"{EmailSenderOptions.SenderAddressKey} is required.");
        }
        else if (options.SenderAddress.Length > EmailMessage.MaxAddressLength || !EmailAddressShape.IsValid(options.SenderAddress.Trim()))
        {
            failures.Add($"{EmailSenderOptions.SenderAddressKey} must be a single plain e-mail address.");
        }
    }

    private static void ValidateDisplayName(EmailSenderOptions options, List<string> failures)
    {
        if (options.SenderDisplayName is not { } displayName)
        {
            return;
        }

        if (displayName.Length > EmailSenderOptions.MaxDisplayNameLength
            || displayName.Any(character => char.IsControl(character) || character is '"' or '<' or '>' or '\\'))
        {
            failures.Add($"{EmailSenderOptions.SenderDisplayNameKey} must be a short single-line text without quotes or angle brackets.");
        }
    }

    private static void ValidateWebBaseUrl(EmailSenderOptions options, bool isDevelopment, List<string> failures)
    {
        if (string.IsNullOrWhiteSpace(options.WebBaseUrl))
        {
            failures.Add($"{EmailSenderOptions.WebBaseUrlKey} is required.");
            return;
        }

        var valid = Uri.TryCreate(options.WebBaseUrl.Trim(), UriKind.Absolute, out var uri)
            && uri.UserInfo.Length == 0
            && uri.Query.Length == 0
            && uri.Fragment.Length == 0
            && uri.AbsolutePath == "/"
            && (uri.Scheme == Uri.UriSchemeHttps || (isDevelopment && uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback));

        if (!valid)
        {
            failures.Add(isDevelopment
                ? $"{EmailSenderOptions.WebBaseUrlKey} must be an https origin (http only for localhost), without path, query or credentials."
                : $"{EmailSenderOptions.WebBaseUrlKey} must be an https origin, without path, query or credentials.");
        }
    }
}
