using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;

namespace AiAnalysis.Infrastructure.Storage;

/// <summary>
/// Where the documents and photos are (app settings <c>StateStorage__blobServiceUri</c>, the same connection the blob trigger uses). Contains
/// no secret: the service signs in with Microsoft Entra, and <see cref="StateStorageOptionsValidator"/> rejects an address with credentials.
/// </summary>
public sealed class StateStorageOptions
{
    public const string SectionName = "StateStorage";

    /// <summary>The blob service endpoint of the documents account (<c>https://&lt;account&gt;.blob.core.windows.net/</c>).</summary>
    public string? BlobServiceUri { get; set; }

    /// <summary>The container Main writes the listing state documents to (read here).</summary>
    public string ListingStateContainer { get; set; } = "listing-state";

    /// <summary>The private photo container (read here).</summary>
    public string PhotosContainer { get; set; } = "photos";

    /// <summary>The container this service writes its result documents to.</summary>
    public string ResultsContainer { get; set; } = "ai-results";
}

/// <summary>
/// The function's own storage account (the host account, <c>AzureWebJobsStorage__accountName</c>): the maintenance marker and the Event Grid
/// dead letters live there, apart from the photos account.
/// </summary>
public sealed class FunctionStorageOptions
{
    public const string SectionName = "AzureWebJobsStorage";

    /// <summary>The storage account name.</summary>
    public string? AccountName { get; set; }

    /// <summary>The container with the marker blob.</summary>
    public string ControlContainer { get; set; } = "ai-control";

    /// <summary>The container Event Grid dead-letters undelivered events into.</summary>
    public string DeadLetterContainer { get; set; } = "eventgrid-deadletter";
}

/// <summary>Validates <see cref="StateStorageOptions"/>. Messages name only the configuration key.</summary>
public sealed partial class StateStorageOptionsValidator : IValidateOptions<StateStorageOptions>
{
    private const string BlobHostSuffix = ".blob.core.windows.net";

    [GeneratedRegex("^[a-z0-9](?:[a-z0-9]|-(?=[a-z0-9])){2,62}$")]
    private static partial Regex ContainerName();

    public ValidateOptionsResult Validate(string? name, StateStorageOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var failures = new List<string>();
        if (string.IsNullOrWhiteSpace(options.BlobServiceUri))
        {
            failures.Add("StateStorage:blobServiceUri is required.");
        }
        else if (!IsValidEndpoint(options.BlobServiceUri))
        {
            failures.Add("StateStorage:blobServiceUri must be an https URL of a storage account blob endpoint (*.blob.core.windows.net) with the path '/' and without credentials, query or fragment.");
        }

        CheckContainer(options.ListingStateContainer, "StateStorage:ListingStateContainer", failures);
        CheckContainer(options.PhotosContainer, "StateStorage:PhotosContainer", failures);
        CheckContainer(options.ResultsContainer, "StateStorage:ResultsContainer", failures);

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }

    private static void CheckContainer(string? value, string key, List<string> failures)
    {
        if (string.IsNullOrWhiteSpace(value) || !ContainerName().IsMatch(value))
        {
            failures.Add($"{key} must be a valid container name (3 to 63 lowercase letters, digits and hyphens).");
        }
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

/// <summary>Validates <see cref="FunctionStorageOptions"/>.</summary>
public sealed partial class FunctionStorageOptionsValidator : IValidateOptions<FunctionStorageOptions>
{
    [GeneratedRegex("^[a-z0-9]{3,24}$")]
    private static partial Regex AccountName();

    [GeneratedRegex("^[a-z0-9](?:[a-z0-9]|-(?=[a-z0-9])){2,62}$")]
    private static partial Regex ContainerName();

    public ValidateOptionsResult Validate(string? name, FunctionStorageOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var failures = new List<string>();
        if (string.IsNullOrWhiteSpace(options.AccountName) || !AccountName().IsMatch(options.AccountName))
        {
            failures.Add("AzureWebJobsStorage:accountName must be a storage account name (3 to 24 lowercase letters and digits).");
        }

        if (string.IsNullOrWhiteSpace(options.ControlContainer) || !ContainerName().IsMatch(options.ControlContainer))
        {
            failures.Add("AzureWebJobsStorage:ControlContainer must be a valid container name.");
        }

        if (string.IsNullOrWhiteSpace(options.DeadLetterContainer) || !ContainerName().IsMatch(options.DeadLetterContainer))
        {
            failures.Add("AzureWebJobsStorage:DeadLetterContainer must be a valid container name.");
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }
}
