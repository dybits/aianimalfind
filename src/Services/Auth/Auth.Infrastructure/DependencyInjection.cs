using Auth.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace Auth.Infrastructure;

/// <summary>Registers the Auth infrastructure services.</summary>
public static class DependencyInjection
{
    /// <summary>
    /// Adds the Auth database context and the validated database options.
    /// Application start fails when <c>ConnectionStrings:AuthDb</c> is missing.
    /// </summary>
    public static IServiceCollection AddAuthInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddOptions<AuthDatabaseOptions>()
            .Configure(options => options.ConnectionString = configuration.GetConnectionString(AuthDatabaseOptions.ConnectionStringName))
            .ValidateOnStart();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<AuthDatabaseOptions>, AuthDatabaseOptionsValidator>());

        services.AddDbContext<AuthDbContext>((serviceProvider, options) =>
        {
            var database = serviceProvider.GetRequiredService<IOptions<AuthDatabaseOptions>>().Value;
            options.UseSqlServer(
                database.ConnectionString,
                sql => sql.EnableRetryOnFailure(maxRetryCount: 6, maxRetryDelay: TimeSpan.FromSeconds(30), errorNumbersToAdd: null));
        });

        services.AddScoped<IAuthDatabaseProbe, AuthDatabaseProbe>();

        return services;
    }
}
