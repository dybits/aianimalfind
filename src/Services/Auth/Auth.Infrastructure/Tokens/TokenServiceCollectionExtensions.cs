using Auth.Infrastructure.Erasure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Auth.Infrastructure.Tokens;

/// <summary>Registers key handling and access-token issuing.</summary>
public static class TokenServiceCollectionExtensions
{
    /// <summary>
    /// Adds the validated JWT options, the signing-key provider and the access-token issuer.
    /// Application start fails (naming the key only) when the signing key is missing or invalid.
    /// </summary>
    public static IServiceCollection AddAuthTokens(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddOptions<JwtOptions>()
            .Bind(configuration.GetSection(JwtOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<JwtOptions>, JwtOptionsValidator>());

        services.TryAddSingleton<ISigningKeyProvider, ConfigurationSigningKeyProvider>();
        services.TryAddSingleton<IAccessTokenIssuer, AccessTokenIssuer>();

        // FEAT-010: the service token Auth uses to call Main's internal erasure route (signed with the same key; never user-callable).
        services.AddOptions<ErasureOptions>()
            .Bind(configuration.GetSection(ErasureOptions.SectionName))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<ErasureOptions>>(provider =>
            new ErasureOptionsValidator(
                configuration[$"{JwtOptions.SectionName}:{nameof(JwtOptions.Audience)}"] ?? new JwtOptions().Audience,
                provider.GetService<IHostEnvironment>()));
        services.TryAddSingleton<IServiceTokenIssuer, ServiceTokenIssuer>();

        services.AddOptions<RefreshTokenOptions>()
            .Bind(configuration.GetSection(RefreshTokenOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();
        services.TryAddSingleton<IRefreshTokenGenerator, RandomRefreshTokenGenerator>();
        services.TryAddScoped<IRefreshSessionRepository, EfRefreshSessionRepository>();
        services.TryAddScoped<IRefreshTokenService, RefreshTokenService>();

        return services;
    }
}
