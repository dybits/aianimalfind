using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Auth.Infrastructure.Erasure;

/// <summary>Registers the account erasure services (FEAT-010).</summary>
public static class ErasureServiceCollectionExtensions
{
    /// <summary>Adds the deletion service and its store. The options and the service token issuer come with <c>AddAuthTokens</c>.</summary>
    public static IServiceCollection AddAuthErasure(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.TryAddScoped<IAccountErasureStore, EfAccountErasureStore>();
        services.TryAddScoped<IAccountDeletionService, AccountDeletionService>();

        return services;
    }
}
