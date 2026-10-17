using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Main.Infrastructure.Persistence;

/// <summary>
/// Applies pending migrations at start-up when <c>Database:ApplyMigrationsOnStartup</c> is <see langword="true"/>. Otherwise it does
/// nothing and never touches the database (a start of Main must not wake the serverless database).
/// </summary>
public sealed partial class MigrationRunner(
    IDatabaseMigrator migrator,
    IOptions<DatabaseOptions> options,
    ILogger<MigrationRunner> logger)
{
    /// <summary>Returns <see langword="true"/> when the migrator ran.</summary>
    public async Task<bool> RunAsync(CancellationToken cancellationToken)
    {
        if (!options.Value.ApplyMigrationsOnStartup)
        {
            LogSkipped(logger);
            return false;
        }

        LogApplying(logger);
        await migrator.MigrateAsync(cancellationToken);
        return true;
    }

    [LoggerMessage(EventId = 8001, Level = LogLevel.Information, Message = "Applying pending database migrations.")]
    private static partial void LogApplying(ILogger logger);

    [LoggerMessage(EventId = 8002, Level = LogLevel.Information, Message = "Automatic migrations are disabled (Database:ApplyMigrationsOnStartup is false).")]
    private static partial void LogSkipped(ILogger logger);
}
