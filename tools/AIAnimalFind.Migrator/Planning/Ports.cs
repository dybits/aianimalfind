using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace AIAnimalFind.Migrator.Planning;

/// <summary>One migration of the build: its id and the operations of its <b>Up</b> method (Down is never read).</summary>
internal sealed record MigrationDefinition(string Id, IReadOnlyList<MigrationOperation> UpOperations);

/// <summary>Reads the compiled migrations of a database. Offline: no connection is opened, no network, no token.</summary>
internal interface IMigrationCatalog
{
    /// <summary>The migrations of the build in order. Throws <see cref="Model.MigratorFailure"/> when one cannot be instantiated.</summary>
    IReadOnlyList<MigrationDefinition> GetMigrations(string database);

    /// <summary>True when the model differs from the last snapshot (a model change without a migration).</summary>
    bool HasPendingModelChanges(string database);

    /// <summary>The SQL of the range (review only, never executed by the tool). <paramref name="from"/> null = from the beginning, <paramref name="to"/> null = to the latest.</summary>
    string GenerateScript(string database, string? from, string? to, bool idempotent);
}

/// <summary>An open, authenticated connection to one database with the two things the tool does there.</summary>
internal interface IDatabaseSession : IAsyncDisposable
{
    /// <summary>The ids in the history table of the database, ascending.</summary>
    Task<IReadOnlyList<string>> GetAppliedMigrationsAsync(CancellationToken cancellationToken);

    /// <summary>Applies every pending migration (EF takes its own application lock and one transaction per migration).</summary>
    Task MigrateAsync(CancellationToken cancellationToken);
}

/// <summary>Opens a database with the Entra token of the migrator and waits for a paused serverless database to resume.</summary>
internal interface IDatabaseConnector
{
    /// <summary>Opens the database. Throws <see cref="Model.MigratorFailure"/> for permission, firewall and resume-timeout problems.</summary>
    Task<IDatabaseSession> OpenAsync(string database, CancellationToken cancellationToken);
}
