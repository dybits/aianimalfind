using Auth.Infrastructure.Erasure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace Auth.Infrastructure.UnverifiedRemoval;

/// <summary>Registers the automatic removal of never-verified accounts (FEAT-040, ADR-0043).</summary>
public static class UnverifiedRemovalServiceCollectionExtensions
{
    /// <summary>
    /// Adds <see cref="UnverifiedRemovalOptions"/> (section <c>UnverifiedRemoval</c>, validated on start, non-secret, never from Key Vault).
    /// Adds the removal pass, its store, the client for Main's removal check and the metrics. The worker is a hosted service that the API registers.
    /// The eraser is mapped onto <see cref="AccountDeletionService"/> here and nowhere else: no type of the API may name <see cref="IUnverifiedAccountEraser"/>.
    /// Nothing connects to a database or to Main here.
    /// </summary>
    public static IServiceCollection AddAuthUnverifiedRemoval(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddOptions<UnverifiedRemovalOptions>()
            .Bind(configuration.GetSection(UnverifiedRemovalOptions.SectionName))
            .ValidateOnStart();
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IValidateOptions<UnverifiedRemovalOptions>, UnverifiedRemovalOptionsValidator>());

        services.AddMetrics();
        services.TryAddSingleton<UnverifiedRemovalMetrics>();
        services.TryAddScoped<IUnverifiedRemovalStore, EfUnverifiedRemovalStore>();
        services.TryAddScoped<IUnverifiedAccountEraser, AccountDeletionService>();
        services.TryAddScoped<UnverifiedRemovalPass>();

        // The question to Main: the same handler as the erase call (no redirect, no cookie), response capped at 16 KB, no retry handler.
        services.AddHttpClient<IMainRemovalCheck, MainRemovalCheckClient>((provider, client) =>
            {
                var baseUrl = provider.GetRequiredService<IOptions<ErasureOptions>>().Value.MainBaseUrl!;
                client.BaseAddress = new Uri(baseUrl.EndsWith('/') ? baseUrl : baseUrl + "/", UriKind.Absolute);
                client.MaxResponseContentBufferSize = MainRemovalCheckClient.MaxResponseBytes;
            })
            .ConfigurePrimaryHttpMessageHandler(ErasureServiceCollectionExtensions.CreateMainHandler);

        return services;
    }
}
