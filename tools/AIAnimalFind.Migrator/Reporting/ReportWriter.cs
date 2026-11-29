using System.Globalization;
using System.Text;
using AIAnimalFind.Migrator.Model;

namespace AIAnimalFind.Migrator.Reporting;

/// <summary>The migrations a change adds to one database.</summary>
internal sealed record NewMigrations(string Database, IReadOnlyList<MigrationInfo> Migrations);

/// <summary>Text of the PR report and the run summaries. Pure: fixed wording, fixed order.</summary>
internal static class ReportWriter
{
    /// <summary>One line per database with new migrations (<c>main: 1 new - AddFoo - expand-only</c>), or <c>no new migrations</c>.</summary>
    public static IReadOnlyList<string> PrReport(IEnumerable<NewMigrations> added)
    {
        ArgumentNullException.ThrowIfNull(added);

        var lines = added
            .Where(a => a.Migrations.Count > 0)
            .OrderBy(a => DatabaseNames.All.ToList().IndexOf(a.Database))
            .Select(a =>
            {
                var names = string.Join(", ", a.Migrations.Select(m => m.Name));
                var reasons = a.Migrations.SelectMany(m => m.Verdict.Reasons).ToList();
                var verdict = a.Migrations.Any(m => m.Verdict.IsDestructive)
                    ? "destructive: " + string.Join("; ", reasons)
                    : "expand-only";
                return string.Create(CultureInfo.InvariantCulture, $"{a.Database}: {a.Migrations.Count} new - {names} - {verdict}");
            })
            .ToList();

        return lines.Count == 0 ? ["no new migrations"] : lines;
    }

    /// <summary>The summary of <c>plan</c>: what is pending per database and which migrations will stop at the approval gate.</summary>
    public static string PlanSummary(SchemaPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);

        var builder = new StringBuilder();
        builder.Append("# Schema plan\n\n");
        builder.Append("| Database | Applied | Pending | Destructive |\n|---|---|---|---|\n");
        foreach (var database in plan.Databases)
        {
            builder.Append(CultureInfo.InvariantCulture, $"| {database.Database} | {database.AppliedCount} | {database.Pending.Count} | {database.PendingDestructive.Count} |\n");
        }

        foreach (var database in plan.Databases.Where(d => d.Pending.Count > 0))
        {
            builder.Append(CultureInfo.InvariantCulture, $"\n## {database.Database}\n\n");
            foreach (var migration in database.Pending)
            {
                var verdict = migration.Verdict.IsDestructive ? "destructive: " + string.Join("; ", migration.Verdict.Reasons) : "expand-only";
                builder.Append(CultureInfo.InvariantCulture, $"- {migration.Id} - {verdict}\n");
            }
        }

        builder.Append(plan.Destructive
            ? "\nA destructive migration is pending: the run stops at the schema approval gate. Read pending-<db>.sql in the schema-plan artifact before approving.\n"
            : "\nNo approval is needed.\n");
        return builder.ToString();
    }

    /// <summary>The run summary of <c>apply</c>: before, pending, applied, status and duration per database.</summary>
    public static string RunSummary(MigrationRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);

        var builder = new StringBuilder();
        builder.Append("# Database migrations\n\n");
        builder.Append("| Database | Before | Pending | Applied | Status | Duration |\n|---|---|---|---|---|---|\n");
        foreach (var d in record.Databases)
        {
            builder.Append(CultureInfo.InvariantCulture, $"| {d.Database} | {d.Before} | {d.Pending} | {d.Applied.Count} | {d.Status} | {d.DurationSeconds:0.0} s |\n");
        }

        foreach (var failed in record.Databases.Where(d => d.Status == DatabaseStatus.Failed))
        {
            builder.Append(CultureInfo.InvariantCulture, $"\nFailed: {failed.Database}");
            builder.Append(failed.FailedMigration is null ? string.Empty : $" / {failed.FailedMigration}");
            builder.Append(failed.SqlErrorNumber is null ? string.Empty : string.Create(CultureInfo.InvariantCulture, $" (SQL error {failed.SqlErrorNumber})"));
            builder.Append(failed.Error is null ? string.Empty : $": {VsoText.Sanitize(failed.Error)}");
            builder.Append('\n');
        }

        return builder.ToString();
    }
}
