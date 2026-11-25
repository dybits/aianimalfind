using Microsoft.Extensions.Options;

namespace AIAnimalFind.Web.Hosting;

/// <summary>
/// Where Web keeps its Data Protection key ring when it is hosted (FEAT-018, ADR-0028): an XML blob in Azure Blob Storage, wrapped by a Key Vault key,
/// both reached with the managed identity. Both addresses are non-secret. In Development nothing is set and the local default ring is used.
/// </summary>
public sealed class WebDataProtectionOptions
{
    /// <summary>The configuration section.</summary>
    public const string SectionName = "DataProtection";

    /// <summary>The key of <see cref="BlobUri"/>.</summary>
    public const string BlobUriKey = SectionName + ":BlobUri";

    /// <summary>The key of <see cref="KeyUri"/>.</summary>
    public const string KeyUriKey = SectionName + ":KeyUri";

    /// <summary>The https address of the blob that holds the key ring XML (for example <c>https://account.blob.core.windows.net/dataprotection/web/keys.xml</c>).</summary>
    public string? BlobUri { get; set; }

    /// <summary>The https address of the Key Vault key that wraps the ring, without a version (for example <c>https://vault.vault.azure.net/keys/web-dataprotection</c>).</summary>
    public string? KeyUri { get; set; }
}

/// <summary>
/// Outside Development both addresses are required and absolute https. In Development both absent is valid (local ring); both present is checked the
/// same way; one without the other is refused. Messages name the key only. Without an environment (a bare service collection in a unit test) the
/// environment counts as Development, because the real host always supplies one.
/// </summary>
public sealed class WebDataProtectionOptionsValidator(IHostEnvironment? environment = null) : IValidateOptions<WebDataProtectionOptions>
{
    /// <inheritdoc/>
    public ValidateOptionsResult Validate(string? name, WebDataProtectionOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var development = environment is null || environment.IsDevelopment();
        var blobMissing = string.IsNullOrWhiteSpace(options.BlobUri);
        var keyMissing = string.IsNullOrWhiteSpace(options.KeyUri);
        var failures = new List<string>();

        if (development && blobMissing && keyMissing)
        {
            return ValidateOptionsResult.Success;
        }

        if (development && blobMissing != keyMissing)
        {
            failures.Add($"{WebDataProtectionOptions.BlobUriKey} and {WebDataProtectionOptions.KeyUriKey} must be set together or both left out.");
            return ValidateOptionsResult.Fail(failures);
        }

        Check(WebDataProtectionOptions.BlobUriKey, options.BlobUri, failures);
        Check(WebDataProtectionOptions.KeyUriKey, options.KeyUri, failures);

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }

    internal static bool IsHttpsAddress(string? value) =>
        Uri.TryCreate(value?.Trim(), UriKind.Absolute, out var uri)
        && uri.Scheme == Uri.UriSchemeHttps
        && uri.UserInfo.Length == 0
        && uri.Query.Length == 0
        && uri.Fragment.Length == 0
        && uri.AbsolutePath.Length > 1;

    private static void Check(string key, string? value, List<string> failures)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            failures.Add($"{key} is required outside Development.");
        }
        else if (!IsHttpsAddress(value))
        {
            failures.Add($"{key} must be an absolute https address with a path, without credentials, query or fragment.");
        }
    }
}
