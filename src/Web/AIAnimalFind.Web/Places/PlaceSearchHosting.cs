using Microsoft.Extensions.Options;

namespace AIAnimalFind.Web.Places;

/// <summary>Registration of the address search (ADR-0019).</summary>
internal static class PlaceSearchHosting
{
    /// <summary>The address search: client, gate, metrics and service (one instance of each, as Web is a single instance, ADR-0019).</summary>
    internal static IServiceCollection AddPlaceSearch(this IServiceCollection services)
    {
        services.AddMetrics();
        services.AddNominatimClient();
        services.AddSingleton<GeocodeGate>();
        services.AddSingleton<PlaceSearchMetrics>();
        services.AddSingleton<IPlaceSearchService, PlaceSearchService>();

        return services;
    }

    /// <summary>
    /// The typed client for Nominatim: no cookies, no redirects, no retry or resilience handler, and none of the handlers that forward the
    /// visitor's address or account to Main or Auth. The total time of a call is the budget the service passes in.
    /// </summary>
    internal static IServiceCollection AddNominatimClient(this IServiceCollection services)
    {
        services.AddHttpClient<IPlaceSearchProvider, NominatimPlaceSearchProvider>((provider, client) =>
                NominatimPlaceSearchProvider.Configure(client, provider.GetRequiredService<IOptions<GeocodingOptions>>().Value))
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
            {
                UseCookies = false,
                AllowAutoRedirect = false,
                PooledConnectionLifetime = TimeSpan.FromMinutes(15),
            });

        return services;
    }
}
