using System.Text.Json;
using System.Text.RegularExpressions;
using AIAnimalFind.Migrator.Classification;
using AIAnimalFind.Migrator.Cli;
using AIAnimalFind.Migrator.Model;
using AIAnimalFind.Migrator.Planning;
using AIAnimalFind.Migrator.Reporting;

namespace AIAnimalFind.Migrator.Commands;

/// <summary>Turns the compiled migrations of a database into the infos (id + verdict) the planner and the report work with.</summary>
internal static class BuildMigrations
{
    public static IReadOnlyList<MigrationInfo> Load(IMigrationCatalog catalog, string database) =>
        catalog.GetMigrations(database)
            .Select(m => new MigrationInfo(m.Id, MigrationClassifier.Classify(m.UpOperations)))
            .ToList();
}

/// <summary>One migration in <c>migrations.json</c>.</summary>
internal sealed record InspectedMigration(string Id, string Verdict, IReadOnlyList<string> Reasons, IReadOnlyList<string> Operations);

/// <summary>One database in <c>migrations.json</c>.</summary>
internal sealed record InspectedDatabase(string Database, IReadOnlyList<InspectedMigration> Migrations);

/// <summary>The file <c>migrations.json</c> (artifact <c>schema</c>).</summary>
internal sealed record InspectFile(IReadOnlyList<InspectedDatabase> Databases);

/// <summary>
/// <c>inspect --out &lt;dir&gt;</c> (CI, no network, no token): migration ids, operations and verdicts per database, the review SQL, and the drift check
/// (R3): a model change without a migration fails the build with the name of the database.
/// </summary>
internal sealed class InspectCommand
{
    private readonly IMigrationCatalog _catalog;
    private readonly ToolLog _log;

    public InspectCommand(IMigrationCatalog catalog, ToolLog log)
    {
        _catalog = catalog;
        _log = log;
    }

    public int Run(string outDirectory)
    {
        var problems = 0;
        var databases = new List<InspectedDatabase>();

        foreach (var database in DatabaseNames.All)
        {
            IReadOnlyList<MigrationDefinition> definitions;
            try
            {
                definitions = _catalog.GetMigrations(database);
                if (_catalog.HasPendingModelChanges(database))
                {
                    _log.Error($"model change without a migration in {database}");
                    problems++;
                }

                OutputFiles.Write(outDirectory, $"review-{database}.sql", _catalog.GenerateScript(database, null, null, idempotent: true));
            }
            catch (MigratorFailure failure)
            {
                _log.Error(failure.Message);
                problems++;
                continue;
            }

            var inspected = definitions.Select(d =>
            {
                var verdict = MigrationClassifier.Classify(d.UpOperations);
                return new InspectedMigration(
                    d.Id,
                    verdict.IsDestructive ? "destructive" : "expand",
                    verdict.Reasons,
                    d.UpOperations.Select(o => o.GetType().Name.Replace("Operation", string.Empty, StringComparison.Ordinal)).ToList());
            }).ToList();
            databases.Add(new InspectedDatabase(database, inspected));
            _log.Info($"{database}: {inspected.Count} migrations, {inspected.Count(m => m.Verdict == "destructive")} destructive");
        }

        OutputFiles.Write(outDirectory, "migrations.json", JsonSerializer.Serialize(new InspectFile(databases), JsonFiles.Options));
        return problems == 0 ? ExitCodes.Ok : ExitCodes.FailedAfterWrite;
    }
}

/// <summary>
/// <c>report --base-files &lt;file&gt;</c> (CI): which migrations a change adds and whether they are expand-only or destructive. Read-only; a missing base list
/// is a warning, never a failure.
/// </summary>
internal sealed partial class ReportCommand
{
    private readonly IMigrationCatalog _catalog;
    private readonly ToolLog _log;

    public ReportCommand(IMigrationCatalog catalog, ToolLog log)
    {
        _catalog = catalog;
        _log = log;
    }

    public int Run(string? baseFilesPath, string? outDirectory)
    {
        IReadOnlyList<string>? files = null;
        if (!string.IsNullOrEmpty(baseFilesPath) && File.Exists(baseFilesPath))
        {
            files = File.ReadAllLines(baseFilesPath);
        }

        var lines = new List<string>();
        var destructiveLines = new List<string>();
        if (files is null)
        {
            _log.Warning("base unknown: the list of added files is not available, so new migrations cannot be listed");
            lines.Add("base unknown");
        }
        else
        {
            var added = AddedMigrationIds(files);
            var report = new List<NewMigrations>();
            foreach (var database in DatabaseNames.All)
            {
                var wanted = added.Where(a => a.Database == database).Select(a => a.Id).ToHashSet(StringComparer.Ordinal);
                if (wanted.Count == 0)
                {
                    continue;
                }

                var known = BuildMigrations.Load(_catalog, database);
                var infos = known.Where(k => wanted.Contains(k.Id)).ToList();
                foreach (var missing in wanted.Except(infos.Select(i => i.Id)))
                {
                    _log.Warning($"{database}: migration file {missing} is not part of the build");
                }

                report.Add(new NewMigrations(database, infos));
                destructiveLines.AddRange(infos.Where(i => i.Verdict.IsDestructive).Select(i => $"{database}: {i.Id} is destructive ({string.Join("; ", i.Verdict.Reasons)}) and will stop at the schema approval gate after merge"));
            }

            lines.AddRange(ReportWriter.PrReport(report));
        }

        foreach (var line in lines)
        {
            _log.Info(line);
        }

        foreach (var warning in destructiveLines)
        {
            _log.Warning(warning);
        }

        if (!string.IsNullOrEmpty(outDirectory))
        {
            var path = OutputFiles.Write(outDirectory, "pr-migrations.md", "# Database migrations in this change\n\n" + string.Join("\n", lines.Select(l => "- " + l)) + "\n");
            _log.Command(VsoText.UploadSummary(path));
        }

        return ExitCodes.Ok;
    }

    /// <summary>The migrations added by a change: files under a service Infrastructure Migrations folder named <c>&lt;14 digits&gt;_&lt;Name&gt;.cs</c> (not .Designer.cs, not the snapshot).</summary>
    internal static IReadOnlyList<(string Database, string Id)> AddedMigrationIds(IEnumerable<string> files)
    {
        var result = new List<(string, string)>();
        foreach (var raw in files)
        {
            var path = raw.Trim().Replace('\\', '/');
            var match = MigrationFile().Match(path);
            if (!match.Success)
            {
                continue;
            }

            var database = match.Groups["service"].Value switch
            {
                "Auth" => DatabaseNames.Auth,
                "Main" => DatabaseNames.Main,
                "AiAnalysis" => DatabaseNames.Ai,
                _ => null,
            };
            if (database is not null)
            {
                result.Add((database, match.Groups["id"].Value));
            }
        }

        return result;
    }

    [GeneratedRegex(@"^src/Services/(?<service>[A-Za-z]+)/[A-Za-z]+\.Infrastructure/(?:.*/)?Migrations/(?<id>\d{14}_\w+)\.cs$", RegexOptions.CultureInvariant)]
    private static partial Regex MigrationFile();
}
