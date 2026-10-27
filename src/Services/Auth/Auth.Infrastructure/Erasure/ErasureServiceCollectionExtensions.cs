using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace Auth.Infrastructure.Erasure;

/// <summary>Registers the account erasure services (FEAT-010).</summary>
public static class ErasureServiceCollectionExtensions
{
    /// <summary>Adds the deletion service, its store, the client for Main and the delivery bookkeeping. The retrier is a hosted service that the API registers. The options and the service token issuer come with <c>AddAuthTokens</c>.</summary>
    public static IServiceCollection AddAuthErasure(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.TryAddScoped<IAccountErasureStore, EfAccountErasureStore>();
        services.TryAddScoped<IAccountDeletionService, AccountDeletionService>();

        // The call to Main: no redirects, no cookies, response capped at 16 KB, no retry handler (the retrier owns retries).
        services.AddHttpClient<IMainErasureClient, MainErasureClient>((provider, client) =>
            {
                var baseUrl = provider.GetRequiredService<IOptions<ErasureOptions>>().Value.MainBaseUrl!;
                client.BaseAddress = new Uri(baseUrl.EndsWith('/') ? baseUrl : baseUrl + "/", UriKind.Absolute);
                client.MaxResponseContentBufferSize = MainErasureClient.MaxResponseBytes;
            })
            .ConfigurePrimaryHttpMessageHandler(CreateMainHandler);

        services.TryAddScoped<IPendingErasureStore, EfPendingErasureStore>();
        services.TryAddScoped<IMainErasureDelivery, MainErasureDelivery>();
        services.TryAddSingleton<ErasureDeliverySignal>();
        services.TryAddSingleton<IErasureDeliverySignal>(provider => provider.GetRequiredService<ErasureDeliverySignal>());

        return services;
    }

    /// <summary>The primary handler of the call to Main: no redirect is followed and no cookie is kept.</summary>
    internal static SocketsHttpHandler CreateMainHandler() => new()
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        PooledConnectionLifetime = TimeSpan.FromMinutes(5),
    };
}
