using AiAnalysis.Infrastructure.Persistence;
using AIAnimalFind.Migrator.Model;
using Auth.Infrastructure.Persistence;
using Main.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AIAnimalFind.Migrator.Ef;

/// <summary>
/// The three databases and their contexts, created by each service's own design-time factory (placeholder connection string that is never opened:
/// no host, no Key Vault, no Azure). The migration assemblies and snapshots are the ones the services run with.
/// </summary>
internal static class EfTargets
{
    public static DbContext Create(string database) => database switch
    {
        DatabaseNames.Auth => new DesignTimeAuthDbContextFactory().CreateDbContext([]),
        DatabaseNames.Main => new DesignTimeMainDbContextFactory().CreateDbContext([]),
        DatabaseNames.Ai => new DesignTimeAiDbContextFactory().CreateDbContext([]),
        _ => throw new MigratorFailure("database must be one of auth, main, ai"),
    };
}
