using Auth.Infrastructure.Accounts;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace Auth.Infrastructure.Google;

/// <summary>Registers the Google sign-in services of the Auth service.</summary>
public static class GoogleServiceCollectionExtensions
{
    /// <summary>
    /// Adds the validated <see cref="GoogleOptions"/>. Nothing is validated, and nothing connects to Google, while
    /// <c>Authentication:Google:Enabled</c> is <see langword="false"/>.
    /// </summary>
    public static IServiceCollection AddAuthGoogle(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.TryAddSingleton(TimeProvider.System);
        services.AddOptions<GoogleOptions>()
            .Bind(configuration.GetSection(GoogleOptions.SectionName))
            .ValidateOnStart();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<GoogleOptions>, GoogleOptionsValidator>());

        // The one HTTP client that talks to Google (keys only): short timeout, no redirects, no retry handler (a failed
        // fetch is retried by the key source's own refresh rules, not by a flood of requests).
        services.AddHttpClient(GoogleSigningKeySource.HttpClientName, client =>
            {
                client.Timeout = TimeSpan.FromSeconds(5);
                client.MaxResponseContentBufferSize = GoogleDocumentRetriever.MaxResponseBytes;
            })
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
            {
                AllowAutoRedirect = false,
                PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            });

        // Nothing is fetched until the first Google sign-in; the keys are then cached (see GoogleSigningKeySource).
        services.TryAddSingleton<IGoogleSigningKeySource>(provider =>
            GoogleSigningKeySource.Create(provider.GetRequiredService<IHttpClientFactory>(), provider.GetRequiredService<TimeProvider>()));
        services.TryAddSingleton<IGoogleIdTokenValidator, GoogleIdTokenValidator>();

        // The replay ledger lives in the Auth database (scoped, like the context it uses).
        services.TryAddScoped<IGoogleSignInRedemptionLedger, EfGoogleSignInRedemptionLedger>();
        services.TryAddScoped<IGoogleSignInRedemptionStore, GoogleSignInRedemptionStore>();

        // Account resolution: create, sign in or link (one transaction, retried once).
        services.TryAddScoped<IGoogleAccountService, GoogleAccountService>();

        return services;
    }
}
