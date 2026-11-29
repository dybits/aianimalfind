using System.Text.Json;
using AIAnimalFind.Migrator.Cli;
using AIAnimalFind.Migrator.Model;
using AIAnimalFind.Migrator.Planning;
using AIAnimalFind.Migrator.Reporting;

namespace AIAnimalFind.Migrator.Commands;

/// <summary>
/// <c>plan --databases ... --out &lt;dir&gt;</c> (stage SchemaPlan): connects to every database the run deploys, reads its history and writes what is pending, with the
/// exact SQL for the approver. Never writes to a database.
/// </summary>
internal sealed class PlanCommand
{
    private readonly IMigrationCatalog _catalog;
    private readonly IDatabaseConnector _connector;
    private readonly ToolLog _log;

    public PlanCommand(IMigrationCatalog catalog, IDatabaseConnector connector, ToolLog log)
    {
        _catalog = catalog;
        _connector = connector;
        _log = log;
    }

    public async Task<int> RunAsync(IReadOnlyList<string> databases, string outDirectory, CancellationToken cancellationToken)
    {
        var plans = new List<DatabasePlan>();
        var failed = false;

        foreach (var database in databases)
        {
            var applied = await ReadAppliedAsync(database, cancellationToken).ConfigureAwait(false);
            var build = BuildMigrations.Load(_catalog, database);
            var outcome = MigrationPlanner.Plan(database, build, applied);
            plans.Add(outcome.Plan);

            if (outcome.Error is not null)
            {
                _log.Error(outcome.Error);
                failed = true;
            }

            if (outcome.Warning is not null)
            {
                _log.Warning(outcome.Warning);
            }

            var buildIds = build.Select(b => b.Id).ToHashSet(StringComparer.Ordinal);
            var lastApplied = applied.Where(buildIds.Contains).OrderBy(a => a, StringComparer.Ordinal).LastOrDefault();
            var script = outcome.Plan.Pending.Count == 0
                ? "-- nothing pending in " + database + "\n"
                : _catalog.GenerateScript(database, lastApplied, null, idempotent: false);
            OutputFiles.Write(outDirectory, $"pending-{database}.sql", script);
            _log.Info($"{database}: {outcome.Plan.AppliedCount} applied, {outcome.Plan.Pending.Count} pending, {outcome.Plan.PendingDestructive.Count} destructive");
        }

        var plan = SchemaPlan.Create(plans);
        OutputFiles.Write(outDirectory, "schema-plan.json", JsonSerializer.Serialize(plan, JsonFiles.Options));
        var summary = OutputFiles.Write(outDirectory, "schema-plan.md", ReportWriter.PlanSummary(plan));
        _log.Command(VsoText.UploadSummary(summary));

        foreach (var destructive in plans.SelectMany(p => p.PendingDestructive.Select(m => (p.Database, Migration: m))))
        {
            _log.Warning($"{destructive.Database}: {destructive.Migration.Id} is destructive ({string.Join("; ", destructive.Migration.Verdict.Reasons)}); the run stops at the schema approval gate");
        }

        _log.Output("destructive", plan.Destructive ? "True" : "False");
        _log.Output("pendingCount", plan.PendingCount.ToString(System.Globalization.CultureInfo.InvariantCulture));
        return failed ? ExitCodes.FailedBeforeWrite : ExitCodes.Ok;
    }

    private async Task<IReadOnlyList<string>> ReadAppliedAsync(string database, CancellationToken cancellationToken)
    {
        var session = await _connector.OpenAsync(database, cancellationToken).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            return await session.GetAppliedMigrationsAsync(cancellationToken).ConfigureAwait(false);
        }
    }
}
