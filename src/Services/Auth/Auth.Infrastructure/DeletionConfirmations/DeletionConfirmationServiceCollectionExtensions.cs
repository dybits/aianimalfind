using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace Auth.Infrastructure.DeletionConfirmations;

/// <summary>Registers the account-deletion confirmation e-mail (FEAT-012, ADR-0024).</summary>
public static class DeletionConfirmationServiceCollectionExtensions
{
    /// <summary>
    /// Adds <see cref="DeletionConfirmationOptions"/> (section <c>DeletionConfirmation</c>, validated on start). The options are non-secret and
    /// never come from Key Vault. Nothing connects to a database or a mail provider here.
    /// </summary>
    public static IServiceCollection AddDeletionConfirmationOptions(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddOptions<DeletionConfirmationOptions>()
            .Bind(configuration.GetSection(DeletionConfirmationOptions.SectionName))
            .ValidateOnStart();
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IValidateOptions<DeletionConfirmationOptions>, DeletionConfirmationOptionsValidator>());

        return services;
    }
}
