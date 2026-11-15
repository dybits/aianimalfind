using System.Diagnostics.CodeAnalysis;
using AiAnalysis.Application.Abstractions;
using AiAnalysis.Domain;
using Azure.AI.OpenAI;
using Azure.Core;
using Microsoft.Extensions.Options;
using OpenAI.Embeddings;

namespace AiAnalysis.Infrastructure.Embeddings;

/// <summary>
/// The settings of the embedding deployment (<c>AzureOpenAI</c> section, app settings <c>AzureOpenAI__Endpoint</c> and
/// <c>AzureOpenAI__EmbeddingDeployment</c>). No secret: the account has local authentication disabled and the service signs in with Entra.
/// </summary>
public sealed class AzureOpenAiOptions
{
    public const string SectionName = "AzureOpenAI";

    /// <summary>The account endpoint: an https URL on <c>*.openai.azure.com</c> without credentials or query.</summary>
    public string? Endpoint { get; set; }

    /// <summary>The deployment name; it is also the model id stored with every vector (<c>text-embedding-3-small</c>).</summary>
    public string? EmbeddingDeployment { get; set; }
}

/// <summary>Validates <see cref="AzureOpenAiOptions"/> at start-up. Messages name only the configuration key.</summary>
public sealed class AzureOpenAiOptionsValidator : IValidateOptions<AzureOpenAiOptions>
{
    private const string HostSuffix = ".openai.azure.com";

    public ValidateOptionsResult Validate(string? name, AzureOpenAiOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var failures = new List<string>();
        if (string.IsNullOrWhiteSpace(options.Endpoint))
        {
            failures.Add("AzureOpenAI:Endpoint is required.");
        }
        else if (!Uri.TryCreate(options.Endpoint, UriKind.Absolute, out var uri)
            || uri.Scheme != Uri.UriSchemeHttps
            || !uri.Host.EndsWith(HostSuffix, StringComparison.OrdinalIgnoreCase)
            || uri.Host.Length == HostSuffix.Length
            || !string.IsNullOrEmpty(uri.UserInfo)
            || !string.IsNullOrEmpty(uri.Query)
            || !string.IsNullOrEmpty(uri.Fragment))
        {
            failures.Add("AzureOpenAI:Endpoint must be an https URL of an Azure OpenAI account (*.openai.azure.com) without credentials, query or fragment.");
        }

        if (string.IsNullOrWhiteSpace(options.EmbeddingDeployment))
        {
            failures.Add("AzureOpenAI:EmbeddingDeployment is required.");
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }
}

/// <summary>
/// <see cref="ITextEmbeddingProvider"/> over Azure OpenAI <c>text-embedding-3-small</c> (1536 dimensions, ADR-0017). Signs in with the credential
/// chain of ADR-0008 (Entra, no key). The client connects on the first call; a failure propagates, so the trigger is retried.
/// </summary>
[ExcludeFromCodeCoverage(Justification = "Thin adapter over the Azure OpenAI SDK; the text it embeds and the callers are unit-tested through ITextEmbeddingProvider. Verified by the live session.")]
internal sealed class AzureOpenAiEmbeddingProvider : ITextEmbeddingProvider
{
    private readonly EmbeddingClient _client;

    public AzureOpenAiEmbeddingProvider(IOptions<AzureOpenAiOptions> options, TokenCredential credential)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(credential);

        var settings = options.Value;
        ModelId = settings.EmbeddingDeployment!;
        _client = new AzureOpenAIClient(new Uri(settings.Endpoint!, UriKind.Absolute), credential).GetEmbeddingClient(settings.EmbeddingDeployment);
    }

    public string ModelId { get; }

    public int Dimensions => ListingEmbedding.Dimensions;

    public async Task<float[]> EmbedAsync(string text, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);

        var result = await _client.GenerateEmbeddingAsync(text, new EmbeddingGenerationOptions { Dimensions = Dimensions }, cancellationToken);
        var vector = result.Value.ToFloats().ToArray();
        return vector.Length == Dimensions
            ? vector
            : throw new InvalidOperationException("The embedding has an unexpected number of dimensions.");
    }
}
