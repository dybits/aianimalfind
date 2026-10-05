using Auth.Infrastructure.Audit;
using Auth.Infrastructure.Identity;
using Auth.Infrastructure.Persistence;
using Auth.Infrastructure.Tokens;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace Auth.Infrastructure;

/// <summary>Registers the Auth infrastructure services.</summary>
public static class DependencyInjection
{
    /// <summary>
    /// Adds the Auth database context, ASP.NET Core Identity and the validated options.
    /// Application start fails when <c>ConnectionStrings:AuthDb</c> is missing. Nothing connects to the database here.
    /// </summary>
    public static IServiceCollection AddAuthInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.TryAddSingleton(TimeProvider.System);

        services.AddOptions<AuthDatabaseOptions>()
            .Configure(options => options.ConnectionString = configuration.GetConnectionString(AuthDatabaseOptions.ConnectionStringName))
            .ValidateOnStart();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<AuthDatabaseOptions>, AuthDatabaseOptionsValidator>());

        services.AddOptions<DatabaseOptions>()
            .Bind(configuration.GetSection(DatabaseOptions.SectionName));

        services.AddDbContext<AuthDbContext>((serviceProvider, options) =>
        {
            var database = serviceProvider.GetRequiredService<IOptions<AuthDatabaseOptions>>().Value;
            options.UseSqlServer(
                database.ConnectionString,
                sql =>
                {
                    sql.EnableRetryOnFailure(maxRetryCount: 6, maxRetryDelay: TimeSpan.FromSeconds(30), errorNumbersToAdd: null);

                    // The history table belongs to the service's own schema, not to dbo.
                    sql.MigrationsHistoryTable(HistoryRepository.DefaultTableName, AuthDbContext.Schema);
                });
        });

        services.AddAuthIdentityCore(configuration)
            .AddEntityFrameworkStores<AuthDbContext>();

        services.AddAuthTokens(configuration);

        services.AddMetrics();
        services.TryAddSingleton<AuthMetrics>();
        services.TryAddSingleton<AuthAudit>();

        services.AddScoped<IAuthDatabaseProbe, AuthDatabaseProbe>();
        services.AddScoped<ILoginAttemptGate, EfLoginAttemptGate>();
        services.AddScoped<IUserEntryDetacher, EfUserEntryDetacher>();
        services.AddScoped<ITransactionRunner, EfTransactionRunner>();
        services.AddSingleton<IUniqueConstraintDetector, SqlServerUniqueConstraintDetector>();
        services.AddScoped<IDatabaseMigrator, EfDatabaseMigrator>();
        services.AddScoped<MigrationRunner>();

        return services;
    }
}
