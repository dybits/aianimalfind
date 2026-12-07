using AiAnalysis.Application;
using AiAnalysis.Application.Abstractions;
using AiAnalysis.Infrastructure.Claude;
using AiAnalysis.Infrastructure.Embeddings;
using AiAnalysis.Infrastructure.Identity;
using AiAnalysis.Infrastructure.Persistence;
using AiAnalysis.Infrastructure.Storage;
using Azure.Core;
using Azure.Storage.Blobs;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace AiAnalysis.Infrastructure;

/// <summary>Registers the AI service: the use cases, the database, the storage clients, the model and embedding adapters, and the validated options.</summary>
public static class DependencyInjection
{
    /// <summary>
    /// Adds everything the functions need. Application start fails when a required setting is missing or carries a credential; a missing
    /// Anthropic key is not a start-up failure (the service then reports "AI disabled: key missing"). Nothing connects to Azure here.
    /// </summary>
    public static IServiceCollection AddAiAnalysis(this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(environment);

        services.AddAiApplication();
        services.AddMetrics();

        services.AddOptions<AiOptions>().Bind(configuration.GetSection(AiOptions.SectionName)).ValidateOnStart();
        services.AddOptions<AiAnalysis.Application.Matching.MatchingOptions>().Bind(configuration.GetSection(AiAnalysis.Application.Matching.MatchingOptions.SectionName)).ValidateOnStart();

        // The key is a secret from Key Vault; it may be absent or the placeholder, which is not a start-up error.
        services.AddOptions<AnthropicKeyOptions>().Bind(configuration.GetSection(AnthropicKeyOptions.SectionName));

        services.AddOptions<ClaudeOptions>().Bind(configuration.GetSection(ClaudeOptions.SectionName)).ValidateOnStart();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<ClaudeOptions>, ClaudeOptionsValidator>());

        services.AddOptions<AzureOpenAiOptions>().Bind(configuration.GetSection(AzureOpenAiOptions.SectionName)).ValidateOnStart();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<AzureOpenAiOptions>, AzureOpenAiOptionsValidator>());

        services.AddOptions<StateStorageOptions>().Bind(configuration.GetSection(StateStorageOptions.SectionName)).ValidateOnStart();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<StateStorageOptions>, StateStorageOptionsValidator>());

        services.AddOptions<FunctionStorageOptions>().Bind(configuration.GetSection(FunctionStorageOptions.SectionName)).ValidateOnStart();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<FunctionStorageOptions>, FunctionStorageOptionsValidator>());

        services.AddOptions<DeadLetterStorageOptions>().Bind(configuration.GetSection(DeadLetterStorageOptions.SectionName)).ValidateOnStart();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<DeadLetterStorageOptions>, DeadLetterStorageOptionsValidator>());

        services.AddOptions<AiDatabaseOptions>()
            .Configure(options => options.ConnectionString = configuration.GetConnectionString(AiDatabaseOptions.ConnectionStringName))
            .ValidateOnStart();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<AiDatabaseOptions>, AiConnectionStringValidator>());

        // One credential chain for application code (ADR-0008): never the default credential.
        services.AddSingleton<TokenCredential>(_ => AzureCredentialFactory.Create(environment));

        services.AddDbContext<AiDbContext>((provider, options) =>
            options.UseAiSqlServer(provider.GetRequiredService<IOptions<AiDatabaseOptions>>().Value.ConnectionString));
        services.AddScoped<EfAiRepository>();
        services.AddScoped<IAiRepository>(provider => provider.GetRequiredService<EfAiRepository>());
        services.AddScoped<IMatchRepository, EfMatchRepository>();
        services.AddScoped<AiAnalysis.Application.Matching.IMatchQuery, EfMatchQuery>();
        services.AddScoped<IMatchTraitSource, EfMatchTraitSource>();
        services.AddScoped<IUnitOfWork>(provider => provider.GetRequiredService<EfAiRepository>());

        services.AddSingleton<IListingStateReader>(provider => new BlobListingStateReader(
            ServiceClient(provider, StateStorageUri(provider)).GetBlobContainerClient(provider.GetRequiredService<IOptions<StateStorageOptions>>().Value.ListingStateContainer)));
        services.AddSingleton<IListingStateRemover>(provider => new BlobListingStateRemover(
            ServiceClient(provider, StateStorageUri(provider)).GetBlobContainerClient(provider.GetRequiredService<IOptions<StateStorageOptions>>().Value.ListingStateContainer)));
        services.AddSingleton<IErasureTombstoneLister>(provider => new BlobErasureTombstoneLister(
            ServiceClient(provider, StateStorageUri(provider)).GetBlobContainerClient(provider.GetRequiredService<IOptions<StateStorageOptions>>().Value.ListingStateContainer)));
        services.AddSingleton<IPhotoReader>(provider => new BlobPhotoReader(
            ServiceClient(provider, StateStorageUri(provider)).GetBlobContainerClient(provider.GetRequiredService<IOptions<StateStorageOptions>>().Value.PhotosContainer)));
        services.AddSingleton<IAiResultsWriter>(provider => new BlobAiResultsWriter(
            ServiceClient(provider, StateStorageUri(provider)).GetBlobContainerClient(provider.GetRequiredService<IOptions<StateStorageOptions>>().Value.ResultsContainer)));
        services.AddSingleton<IMaintenanceMarker>(provider => new BlobMaintenanceMarker(
            ServiceClient(provider, FunctionStorageUri(provider)).GetBlobContainerClient(provider.GetRequiredService<IOptions<FunctionStorageOptions>>().Value.ControlContainer)));
        services.AddSingleton<IScoringControlStore>(provider => new BlobScoringControlStore(
            ServiceClient(provider, FunctionStorageUri(provider)).GetBlobContainerClient(provider.GetRequiredService<IOptions<FunctionStorageOptions>>().Value.ControlContainer)));
        services.AddSingleton<IDeadLetterReader>(provider => new BlobDeadLetterReader(
            ServiceClient(provider, new Uri(provider.GetRequiredService<IOptions<DeadLetterStorageOptions>>().Value.BlobServiceUri!, UriKind.Absolute))
                .GetBlobContainerClient(provider.GetRequiredService<IOptions<DeadLetterStorageOptions>>().Value.ContainerName)));

        services.AddSingleton<IClaudeCaller, AnthropicCaller>();
        services.AddSingleton<ITraitExtractor>(provider => new ClaudeTraitExtractor(
            provider.GetRequiredService<IClaudeCaller>(),
            provider.GetRequiredService<IOptions<ClaudeOptions>>(),
            provider.GetRequiredService<TimeProvider>(),
            provider.GetRequiredService<Microsoft.Extensions.Logging.ILogger<ClaudeTraitExtractor>>()));
        services.AddSingleton<IAuthorContextExtractor>(provider => new ClaudeContextExtractor(
            provider.GetRequiredService<IClaudeCaller>(),
            provider.GetRequiredService<IOptions<ClaudeOptions>>(),
            provider.GetRequiredService<TimeProvider>(),
            provider.GetRequiredService<Microsoft.Extensions.Logging.ILogger<ClaudeContextExtractor>>()));
        services.AddSingleton<ITextEmbeddingProvider, AzureOpenAiEmbeddingProvider>();

        return services;
    }

    private static Uri StateStorageUri(IServiceProvider provider) =>
        new(provider.GetRequiredService<IOptions<StateStorageOptions>>().Value.BlobServiceUri!, UriKind.Absolute);

    private static Uri FunctionStorageUri(IServiceProvider provider) =>
        new($"https://{provider.GetRequiredService<IOptions<FunctionStorageOptions>>().Value.AccountName}.blob.core.windows.net/", UriKind.Absolute);

    private static BlobServiceClient ServiceClient(IServiceProvider provider, Uri endpoint) =>
        new(endpoint, provider.GetRequiredService<TokenCredential>(), BlobClients.Options());
}
