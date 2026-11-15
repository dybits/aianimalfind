using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Options;

namespace AiAnalysis.Infrastructure.Persistence;

/// <summary>The one place that configures how <see cref="AiDbContext"/> talks to SQL Server (runtime and design time alike).</summary>
internal static class AiDbContextOptionsExtensions
{
    /// <summary>
    /// SQL Server with the retry strategy of the serverless database (the first connection after an auto-pause fails for tens of seconds),
    /// NetTopologySuite for the <c>geography</c> column, and the migrations history table in the service's own schema.
    /// </summary>
    public static DbContextOptionsBuilder UseAiSqlServer(this DbContextOptionsBuilder options, string? connectionString)
    {
        ArgumentNullException.ThrowIfNull(options);

        return options.UseSqlServer(
            connectionString,
            sql =>
            {
                sql.UseNetTopologySuite();
                sql.EnableRetryOnFailure(maxRetryCount: 6, maxRetryDelay: TimeSpan.FromSeconds(30), errorNumbersToAdd: null);
                sql.MigrationsHistoryTable(HistoryRepository.DefaultTableName, AiDbContext.Schema);
            });
    }
}

/// <summary>
/// Lets EF Core tooling (<c>migrations add</c>, <c>has-pending-model-changes</c>) create the context <b>without building the host</b>: no
/// configuration provider, no Key Vault, no Azure and no network. The connection string is a placeholder without credentials that is never
/// opened. Commands that do connect (<c>database update</c>) are given the real connection string explicitly with <c>--connection</c>.
/// </summary>
public sealed class DesignTimeAiDbContextFactory : Microsoft.EntityFrameworkCore.Design.IDesignTimeDbContextFactory<AiDbContext>
{
    /// <summary>A syntactically valid connection string with no credentials. It is never used to connect.</summary>
    public const string PlaceholderConnectionString = "Server=(design-time);Database=ai;Encrypt=True";

    public AiDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<AiDbContext>();
        options.UseAiSqlServer(PlaceholderConnectionString);
        return new AiDbContext(options.Options);
    }
}

/// <summary>
/// The AI database settings. The connection string is bound from <c>ConnectionStrings:AiDb</c> (app setting <c>ConnectionStrings__AiDb</c>).
/// It holds no secret: the function signs in with Microsoft Entra (managed identity in Azure, the developer's <c>az login</c> locally), and
/// <see cref="AiConnectionStringValidator"/> rejects anything that carries a credential.
/// </summary>
public sealed class AiDatabaseOptions
{
    /// <summary>The configuration key (under <c>ConnectionStrings</c>).</summary>
    public const string ConnectionStringName = "AiDb";

    /// <summary>The full configuration path of the connection string, used in messages.</summary>
    public const string ConnectionStringKey = "ConnectionStrings:" + ConnectionStringName;

    /// <summary>The AI database connection string without any credential. Never log it.</summary>
    public string? ConnectionString { get; set; }
}

/// <summary>Fails the start when the connection string is missing, malformed or carries a credential. Messages name the configuration key only.</summary>
public sealed class AiConnectionStringValidator : IValidateOptions<AiDatabaseOptions>
{
    public ValidateOptionsResult Validate(string? name, AiDatabaseOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var key = AiDatabaseOptions.ConnectionStringKey;
        if (string.IsNullOrWhiteSpace(options.ConnectionString))
        {
            return ValidateOptionsResult.Fail($"Missing required configuration '{key}'.");
        }

        SqlConnectionStringBuilder builder;
        try
        {
            builder = new SqlConnectionStringBuilder(options.ConnectionString);
        }
        catch (ArgumentException)
        {
            return ValidateOptionsResult.Fail($"Configuration '{key}' is not a valid connection string.");
        }
        catch (FormatException)
        {
            return ValidateOptionsResult.Fail($"Configuration '{key}' is not a valid connection string.");
        }

        if (!string.IsNullOrEmpty(builder.Password))
        {
            return ValidateOptionsResult.Fail($"Configuration '{key}' must not contain a password: the service signs in with Microsoft Entra only.");
        }

        if (!string.IsNullOrEmpty(builder.UserID))
        {
            return ValidateOptionsResult.Fail($"Configuration '{key}' must not contain a user id: the service signs in with Microsoft Entra only.");
        }

        if (builder.IntegratedSecurity)
        {
            return ValidateOptionsResult.Fail($"Configuration '{key}' must not use integrated security: the service signs in with Microsoft Entra only.");
        }

        if (builder.Authentication is not (SqlAuthenticationMethod.ActiveDirectoryDefault or SqlAuthenticationMethod.ActiveDirectoryManagedIdentity))
        {
            return ValidateOptionsResult.Fail($"Configuration '{key}' must set Authentication to 'Active Directory Default' or 'Active Directory Managed Identity'.");
        }

        if (builder.Encrypt == SqlConnectionEncryptOption.Optional)
        {
            return ValidateOptionsResult.Fail($"Configuration '{key}' must not turn encryption off.");
        }

        return ValidateOptionsResult.Success;
    }
}
