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

        return services;
    }
}
