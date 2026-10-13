using Main.Application.Abstractions;
using Main.Application.Listings;
using Main.Infrastructure.Outbox;
using Main.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace Main.Infrastructure;

/// <summary>Registers the Main infrastructure services.</summary>
public static class DependencyInjection
{
    /// <summary>
    /// Adds the Main database context, the persistence ports and the validated options. Application start fails when
    /// <c>ConnectionStrings:MainDb</c> is missing or carries a credential. Nothing connects to the database here.
    /// </summary>
    public static IServiceCollection AddMainInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.TryAddSingleton(TimeProvider.System);

        services.AddOptions<MainDatabaseOptions>()
            .Configure(options => options.ConnectionString = configuration.GetConnectionString(MainDatabaseOptions.ConnectionStringName))
            .ValidateOnStart();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<MainDatabaseOptions>, MainConnectionStringValidator>());

        services.AddOptions<DatabaseOptions>()
            .Bind(configuration.GetSection(DatabaseOptions.SectionName));

        services.AddOptions<ListingsOptions>()
            .Bind(configuration.GetSection(ListingsOptions.SectionName))
            .ValidateOnStart();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<ListingsOptions>, ListingsOptionsValidator>());

        services.AddDbContext<MainDbContext>((serviceProvider, options) =>
        {
            var database = serviceProvider.GetRequiredService<IOptions<MainDatabaseOptions>>().Value;
            options.UseMainSqlServer(database.ConnectionString);
        });

        services.AddSingleton<ISequentialIdGenerator, EfSequentialIdGenerator>();
        services.AddScoped<IMainDatabaseProbe, MainDatabaseProbe>();
        services.AddScoped<IListingRepository, EfListingRepository>();
        services.AddScoped<IListingQueries, EfListingQueries>();
        services.AddScoped<IAuthorDirectory, EfAuthorDirectory>();
        services.AddScoped<IOutbox, OutboxWriter>();
        services.AddScoped<IQuotaCounter, EfQuotaCounter>();
        services.AddScoped<IUnitOfWork, EfUnitOfWork>();
        services.AddScoped<IDatabaseMigrator, EfDatabaseMigrator>();
        services.AddScoped<MigrationRunner>();

        return services;
    }
}
