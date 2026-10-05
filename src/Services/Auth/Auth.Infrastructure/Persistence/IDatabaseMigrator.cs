namespace Auth.Infrastructure.Persistence;

/// <summary>Applies the pending database migrations. Port used by <see cref="MigrationRunner"/>.</summary>
public interface IDatabaseMigrator
{
    /// <summary>Brings the database to the latest migration.</summary>
    Task MigrateAsync(CancellationToken cancellationToken);
}
