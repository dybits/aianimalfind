using AIAnimalFind.Migrator.Model;
using AIAnimalFind.Migrator.Planning;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace AIAnimalFind.Migrator.Ef;

/// <summary>
/// Reads the compiled migrations through EF Core's design-time services. Read-only: it never calls anything that opens a connection (the context
/// holds the design-time placeholder string, so a call that did would fail at once, not hang).
/// </summary>
internal sealed class EfMigrationCatalog : IMigrationCatalog
{
    public IReadOnlyList<MigrationDefinition> GetMigrations(string database)
    {
        using var context = EfTargets.Create(database);
        var assembly = context.GetService<IMigrationsAssembly>();
        var provider = context.Database.ProviderName;

        var result = new List<MigrationDefinition>();
        foreach (var (id, type) in assembly.Migrations.OrderBy(m => m.Key, StringComparer.Ordinal))
        {
            try
            {
                var migration = assembly.CreateMigration(type, provider!);
                result.Add(new MigrationDefinition(id, migration.UpOperations));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                throw new MigratorFailure($"migration {id} in {database} cannot be instantiated", ex);
            }
        }

        return result;
    }

    public bool HasPendingModelChanges(string database)
    {
        using var context = EfTargets.Create(database);
        return context.Database.HasPendingModelChanges();
    }

    public string GenerateScript(string database, string? from, string? to, bool idempotent)
    {
        using var context = EfTargets.Create(database);
        var migrator = context.GetService<IMigrator>();
        var options = idempotent ? MigrationsSqlGenerationOptions.Idempotent : MigrationsSqlGenerationOptions.Default;
        return migrator.GenerateScript(from, to, options);
    }
}
