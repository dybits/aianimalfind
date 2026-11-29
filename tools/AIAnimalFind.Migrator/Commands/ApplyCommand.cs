using System.Text.Json;
using AIAnimalFind.Migrator.Cli;
using AIAnimalFind.Migrator.Connection;
using AIAnimalFind.Migrator.Model;
using AIAnimalFind.Migrator.Planning;
using AIAnimalFind.Migrator.Reporting;

namespace AIAnimalFind.Migrator.Commands;

/// <summary>
/// <c>apply</c> (step 0 of the Rollout job): re-reads every database, enforces the approval gate <b>before any write</b>, then applies the pending migrations
/// database by database in the fixed order and stops at the first failure. Exit codes: 0 ok, 1 failed after a write may have started, 2 failed before any write.
/// </summary>
internal sealed class ApplyCommand
{
    private readonly IMigrationCatalog _catalog;
    private readonly IDatabaseConnector _connector;
    private readonly IApprovalEvidence _evidence;
    private readonly TimeProvider _time;
    private readonly ToolLog _log;

    public ApplyCommand(IMigrationCatalog catalog, IDatabaseConnector connector, IApprovalEvidence evidence, TimeProvider time, ToolLog log)
    {
        _catalog = catalog;
        _connector = connector;
        _evidence = evidence;
        _time = time;
        _log = log;
    }

    public async Task<int> RunAsync(string planPath, string approvedText, IReadOnlyList<string> databases, string? recordDirectory, CancellationToken cancellationToken)
    {
        if (!bool.TryParse(approvedText, out var approved))
        {
            _log.Error("--approved must be True or False");
            return ExitCodes.FailedBeforeWrite;
        }

        SchemaPlan plan;
        try
        {
            plan = JsonSerializer.Deserialize<SchemaPlan>(File.ReadAllText(planPath), JsonFiles.Options) ?? throw new JsonException("empty plan");
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            _log.Error("the schema plan could not be read");
            return ExitCodes.FailedBeforeWrite;
        }

        var results = databases.ToDictionary(d => d, d => NotAttempted(d), StringComparer.Ordinal);
        var sessions = new List<(string Database, IDatabaseSession Session)>();
        var writeStarted = false;
        try
        {
            // Phase 1, no write: open every database, read its history, plan again.
            var current = new List<DatabasePlan>();
            foreach (var database in databases)
            {
                var session = await _connector.OpenAsync(database, cancellationToken).ConfigureAwait(false);
                sessions.Add((database, session));
                var applied = await session.GetAppliedMigrationsAsync(cancellationToken).ConfigureAwait(false);
                var outcome = MigrationPlanner.Plan(database, BuildMigrations.Load(_catalog, database), applied);
                if (outcome.Error is not null)
                {
                    return Refuse(results, databases, outcome.Error, recordDirectory);
                }

                if (outcome.Warning is not null)
                {
                    _log.Warning(outcome.Warning);
                }

                current.Add(outcome.Plan);
                results[database] = results[database] with { Before = outcome.Plan.AppliedCount, Pending = outcome.Plan.Pending.Count };
            }

            // Gate: before the first write.
            var decision = await ApprovalEnforcer.EnforceAsync(current, plan, approved, _evidence, cancellationToken).ConfigureAwait(false);
            if (!decision.Allowed)
            {
                return Refuse(results, databases, decision.Message!, recordDirectory);
            }

            // Phase 2: apply in the fixed order, stop at the first failure.
            writeStarted = true;
            var failed = false;
            for (var i = 0; i < databases.Count; i++)
            {
                var database = databases[i];
                var databasePlan = current[i];
                if (failed)
                {
                    break;
                }

                if (databasePlan.Pending.Count == 0)
                {
                    results[database] = results[database] with { Status = DatabaseStatus.UpToDate };
                    _log.Info($"{database}: up to date, 0 pending");
                    continue;
                }

                var started = _time.GetTimestamp();
                var session = sessions[i].Session;
                try
                {
                    _log.Info($"{database}: applying {databasePlan.Pending.Count} migration(s)");
                    await session.MigrateAsync(cancellationToken).ConfigureAwait(false);
                    var after = await session.GetAppliedMigrationsAsync(cancellationToken).ConfigureAwait(false);
                    var missing = BuildMigrations.Load(_catalog, database).Select(m => m.Id).Where(id => !after.Contains(id, StringComparer.Ordinal)).ToList();
                    if (missing.Count > 0)
                    {
                        throw new MigratorFailure($"migration {missing[0]} is missing from the history of {database} after apply", ExitCodes.FailedAfterWrite);
                    }

                    results[database] = results[database] with
                    {
                        Applied = databasePlan.Pending.Select(p => p.Id).ToList(),
                        Status = DatabaseStatus.Applied,
                        DurationSeconds = Seconds(started),
                    };
                    _log.Info($"{database}: applied {databasePlan.Pending.Count} migration(s)");
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    failed = true;
                    results[database] = await FailedResultAsync(results[database], session, databasePlan, ex, Seconds(started), cancellationToken).ConfigureAwait(false);
                    _log.Error($"{database}: migration {results[database].FailedMigration} failed: {results[database].Error}");
                }
            }

            return Finish(results, databases, failed ? "failed" : "applied", recordDirectory, failed ? ExitCodes.FailedAfterWrite : ExitCodes.Ok);
        }
        catch (MigratorFailure failure)
        {
            // Opening or reading a database failed: nothing has been applied yet.
            return Refuse(results, databases, failure.Message, recordDirectory, failure.ExitCode);
        }
        catch (Exception ex) when (ex is not OperationCanceledException && !writeStarted)
        {
            // Anything else before the first write (a SQL error while reading the history, an unreadable plan): nothing was applied, so exit 2 with a record.
            return Refuse(results, databases, SqlErrorMap.SafeText(ex), recordDirectory);
        }
        finally
        {
            foreach (var (_, session) in sessions)
            {
                await session.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    private static async Task<DatabaseResult> FailedResultAsync(
        DatabaseResult before, IDatabaseSession session, DatabasePlan plan, Exception exception, double seconds, CancellationToken cancellationToken)
    {
        var failedId = plan.Pending[0].Id;
        try
        {
            var applied = await session.GetAppliedMigrationsAsync(cancellationToken).ConfigureAwait(false);
            failedId = plan.Pending.Select(p => p.Id).FirstOrDefault(id => !applied.Contains(id, StringComparer.Ordinal)) ?? failedId;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The connection is gone: the first pending id is the best name we have.
        }

        var message = SqlErrorMap.Classify(exception) == SqlErrorKind.PermissionDenied
            ? SqlErrorMap.PermissionMessage(plan.Database)
            : SqlErrorMap.SafeText(exception);
        return before with
        {
            Status = DatabaseStatus.Failed,
            DurationSeconds = seconds,
            FailedMigration = failedId,
            SqlErrorNumber = SqlErrorMap.NumberOf(exception),
            Error = VsoText.Sanitize(message),
        };
    }

    private int Refuse(Dictionary<string, DatabaseResult> results, IReadOnlyList<string> databases, string message, string? recordDirectory, int exitCode = ExitCodes.FailedBeforeWrite)
    {
        _log.Error(message);
        return Finish(results, databases, "refused", recordDirectory, exitCode);
    }

    private int Finish(Dictionary<string, DatabaseResult> results, IReadOnlyList<string> databases, string result, string? recordDirectory, int exitCode)
    {
        var record = new MigrationRecord(
            databases.All(d => results[d].Status == DatabaseStatus.UpToDate) && result == "applied" ? "up-to-date" : result,
            databases.Select(d => results[d]).ToList());
        var summary = ReportWriter.RunSummary(record);
        _log.Info(summary);

        if (!string.IsNullOrEmpty(recordDirectory))
        {
            OutputFiles.Write(recordDirectory, "migration-record.json", JsonSerializer.Serialize(record, JsonFiles.Options));
            var path = OutputFiles.Write(recordDirectory, "migration-summary.md", summary);
            _log.Command(VsoText.UploadSummary(path));
        }

        return exitCode;
    }

    private double Seconds(long started) => Math.Round(_time.GetElapsedTime(started).TotalSeconds, 1);

    private static DatabaseResult NotAttempted(string database) =>
        new(database, 0, 0, [], DatabaseStatus.NotAttempted, 0, null, null, null);

}
