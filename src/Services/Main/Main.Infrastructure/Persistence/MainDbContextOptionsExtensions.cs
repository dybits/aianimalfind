using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Main.Infrastructure.Persistence;

/// <summary>The one place that configures how <see cref="MainDbContext"/> talks to SQL Server (runtime and design time alike).</summary>
internal static class MainDbContextOptionsExtensions
{
    /// <summary>
    /// SQL Server with the retry strategy of the serverless database, NetTopologySuite for the <c>geography</c> columns and the
    /// migrations history table in the service's own schema. The runtime registration and the design-time factory both call this,
    /// so the model and the migrations configuration can never differ between them.
    /// </summary>
    public static DbContextOptionsBuilder UseMainSqlServer(this DbContextOptionsBuilder options, string? connectionString)
    {
        ArgumentNullException.ThrowIfNull(options);

        return options.UseSqlServer(
            connectionString,
            sql =>
            {
                sql.UseNetTopologySuite();
                sql.EnableRetryOnFailure(maxRetryCount: 6, maxRetryDelay: TimeSpan.FromSeconds(30), errorNumbersToAdd: null);

                // The history table belongs to the service's own schema, not to dbo.
                sql.MigrationsHistoryTable(HistoryRepository.DefaultTableName, MainDbContext.Schema);
            });
    }
}
