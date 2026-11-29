using AIAnimalFind.Migrator.Planning;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace AIAnimalFind.Migrator.UnitTests;

/// <summary>A throw-away directory for the files a command writes. Deleted on dispose.</summary>
internal sealed class TempDirectory : IDisposable
{
    public TempDirectory()
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "migrator-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path);
    }

    public string Path { get; }

    public string File(string name) => System.IO.Path.Combine(Path, name);

    public string Read(string name) => System.IO.File.ReadAllText(File(name));

    public void Dispose()
    {
        try
        {
            Directory.Delete(Path, recursive: true);
        }
        catch (IOException)
        {
            // best effort
        }
    }
}

/// <summary>Hand-made migration definitions: <c>Expand</c> creates a table, <c>Drop</c> drops a column.</summary>
internal static class Fixtures
{
    public static MigrationDefinition Expand(string id) =>
        new(id, [new CreateTableOperation { Schema = "main", Name = "T" + id[^4..] }]);

    public static MigrationDefinition Drop(string id) =>
        new(id, [new DropColumnOperation { Schema = "main", Table = "Listings", Name = "Foo" }]);
}

/// <summary>An in-memory catalog: migrations and drift flags per database.</summary>
internal sealed class FakeCatalog : IMigrationCatalog
{
    public Dictionary<string, List<MigrationDefinition>> Migrations { get; } = new()
    {
        ["auth"] = [],
        ["main"] = [],
        ["ai"] = [],
    };

    public HashSet<string> Drift { get; } = [];

    public IReadOnlyList<MigrationDefinition> GetMigrations(string database) => Migrations[database];

    public bool HasPendingModelChanges(string database) => Drift.Contains(database);

    public string GenerateScript(string database, string? from, string? to, bool idempotent) =>
        $"-- script {database} from={from ?? "start"} to={to ?? "latest"} idempotent={idempotent}\n";
}

/// <summary>A database that remembers what was applied. <see cref="MigrateException"/> makes <c>MigrateAsync</c> fail after applying <see cref="AppliedBeforeFailure"/>.</summary>
internal sealed class FakeSession : IDatabaseSession
{
    private readonly List<string> _applied;
    private readonly List<string> _pendingOnMigrate;

    public FakeSession(IEnumerable<string> applied, IEnumerable<string> pendingOnMigrate)
    {
        _applied = applied.ToList();
        _pendingOnMigrate = pendingOnMigrate.ToList();
    }

    public int MigrateCalls { get; private set; }

    public Exception? MigrateException { get; init; }

    public IReadOnlyList<string> AppliedBeforeFailure { get; init; } = [];

    public IReadOnlyList<string> Applied => _applied;

    public Task<IReadOnlyList<string>> GetAppliedMigrationsAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<string>>(_applied.OrderBy(a => a, StringComparer.Ordinal).ToList());

    public Task MigrateAsync(CancellationToken cancellationToken)
    {
        MigrateCalls++;
        if (MigrateException is not null)
        {
            _applied.AddRange(AppliedBeforeFailure);
            throw MigrateException;
        }

        _applied.AddRange(_pendingOnMigrate);
        return Task.CompletedTask;
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

/// <summary>Hands out one <see cref="FakeSession"/> per database and counts how often each was opened.</summary>
internal sealed class FakeConnector : IDatabaseConnector
{
    public Dictionary<string, FakeSession> Sessions { get; } = [];

    public Dictionary<string, Exception> OpenFailures { get; } = [];

    public List<string> Opened { get; } = [];

    public Task<IDatabaseSession> OpenAsync(string database, CancellationToken cancellationToken)
    {
        Opened.Add(database);
        if (OpenFailures.TryGetValue(database, out var failure))
        {
            throw failure;
        }

        return Task.FromResult<IDatabaseSession>(Sessions[database]);
    }
}

/// <summary>Evidence with a fixed answer that counts its calls.</summary>
internal sealed class FakeEvidence(bool present) : IApprovalEvidence
{
    public int Calls { get; private set; }

    public Task<bool> HasApprovalAsync(CancellationToken cancellationToken)
    {
        Calls++;
        return Task.FromResult(present);
    }
}
