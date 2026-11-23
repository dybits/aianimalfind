using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;

namespace Main.Infrastructure.Storage;

/// <summary>
/// Where the photos are stored (<c>Storage</c> section). Contains no secret: the container is private and Main signs in with Microsoft
/// Entra (ADR-0012 section 5, ADR-0013); <see cref="StorageOptionsValidator"/> rejects an endpoint that carries a credential.
/// </summary>
public sealed class StorageOptions
{
    public const string SectionName = "Storage";
    public const string BlobEndpointKey = SectionName + ":BlobEndpoint";
    public const string PhotosContainerKey = SectionName + ":PhotosContainer";
    public const string ListingStateContainerKey = SectionName + ":ListingStateContainer";
    public const string AiResultsContainerKey = SectionName + ":AiResultsContainer";

    /// <summary>The blob service endpoint of the storage account: an https URL, host <c>*.blob.core.windows.net</c>, path <c>/</c>, no query.</summary>
    public string? BlobEndpoint { get; set; }

    /// <summary>The name of the private container that holds the photos.</summary>
    public string PhotosContainer { get; set; } = "photos";

    /// <summary>The name of the private container Main writes the listing state documents to (ADR-0016); the AI service reads it.</summary>
    public string ListingStateContainer { get; set; } = "listing-state";

    /// <summary>The name of the private container the AI service writes its result documents to (ADR-0016); Main reads it for the author's matches.</summary>
    public string AiResultsContainer { get; set; } = "ai-results";
}

/// <summary>Validates <see cref="StorageOptions"/>. Messages name only the configuration key, never its value.</summary>
public sealed partial class StorageOptionsValidator : IValidateOptions<StorageOptions>
{
    private const string BlobHostSuffix = ".blob.core.windows.net";

    [GeneratedRegex("^[a-z0-9](?:[a-z0-9]|-(?=[a-z0-9])){2,62}$")]
    private static partial Regex ContainerName();

    public ValidateOptionsResult Validate(string? name, StorageOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var failures = new List<string>();

        if (string.IsNullOrWhiteSpace(options.BlobEndpoint))
        {
            failures.Add($"{StorageOptions.BlobEndpointKey} is required.");
        }
        else if (!IsValidEndpoint(options.BlobEndpoint))
        {
            failures.Add(
                $"{StorageOptions.BlobEndpointKey} must be an https URL of a storage account blob endpoint (*{BlobHostSuffix}) with the path '/' and without credentials, query or fragment.");
        }

        if (string.IsNullOrWhiteSpace(options.PhotosContainer) || !ContainerName().IsMatch(options.PhotosContainer))
        {
            failures.Add($"{StorageOptions.PhotosContainerKey} must be a valid container name (3 to 63 lowercase letters, digits and hyphens).");
        }

        if (string.IsNullOrWhiteSpace(options.ListingStateContainer) || !ContainerName().IsMatch(options.ListingStateContainer))
        {
            failures.Add($"{StorageOptions.ListingStateContainerKey} must be a valid container name (3 to 63 lowercase letters, digits and hyphens).");
        }

        if (string.IsNullOrWhiteSpace(options.AiResultsContainer) || !ContainerName().IsMatch(options.AiResultsContainer))
        {
            failures.Add($"{StorageOptions.AiResultsContainerKey} must be a valid container name (3 to 63 lowercase letters, digits and hyphens).");
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }

    private static bool IsValidEndpoint(string value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri)
        && uri.Scheme == Uri.UriSchemeHttps
        && uri.Host.EndsWith(BlobHostSuffix, StringComparison.OrdinalIgnoreCase)
        && uri.Host.Length > BlobHostSuffix.Length
        && string.IsNullOrEmpty(uri.UserInfo)
        && string.IsNullOrEmpty(uri.Query)
        && string.IsNullOrEmpty(uri.Fragment)
        && uri.AbsolutePath == "/";
}
