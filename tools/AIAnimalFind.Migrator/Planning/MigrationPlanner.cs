using AIAnimalFind.Migrator.Model;

namespace AIAnimalFind.Migrator.Planning;

/// <summary>The plan of one database plus the problems found while planning it.</summary>
internal sealed record PlanOutcome(DatabasePlan Plan, string? Error, string? Warning);

/// <summary>Compares the migrations of this build with the history table of a database. Pure: no EF, no network.</summary>
internal static class MigrationPlanner
{
    public static PlanOutcome Plan(string database, IReadOnlyList<MigrationInfo> build, IReadOnlyList<string> applied)
    {
        ArgumentException.ThrowIfNullOrEmpty(database);
        ArgumentNullException.ThrowIfNull(build);
        ArgumentNullException.ThrowIfNull(applied);

        var appliedSet = new HashSet<string>(applied, StringComparer.Ordinal);
        var buildIds = new HashSet<string>(build.Select(b => b.Id), StringComparer.Ordinal);

        var pending = build.Where(b => !appliedSet.Contains(b.Id)).ToList();
        var unknown = applied.Where(a => !buildIds.Contains(a)).OrderBy(a => a, StringComparer.Ordinal).ToList();
        var plan = new DatabasePlan(database, applied.Count, pending, unknown);

        if (unknown.Count == 0)
        {
            return new PlanOutcome(plan, null, null);
        }

        var names = string.Join(", ", unknown);
        return pending.Count > 0
            ? new PlanOutcome(plan, $"schema of {database} is ahead of this build (history has {names}) and {pending.Count} migration(s) are pending", null)
            : new PlanOutcome(plan, null, $"database {database} has migrations this build does not know: {names}");
    }
}
