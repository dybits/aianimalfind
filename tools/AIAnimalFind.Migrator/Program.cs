using AIAnimalFind.Migrator.Ado;
using AIAnimalFind.Migrator.Cli;
using AIAnimalFind.Migrator.Commands;
using AIAnimalFind.Migrator.Ef;
using AIAnimalFind.Migrator.Model;
using AIAnimalFind.Migrator.Planning;

namespace AIAnimalFind.Migrator;

/// <summary>Entry point of the migration tool.</summary>
public static class Program
{
    /// <summary>Runs the tool.</summary>
    public static async Task<int> Main(string[] args)
    {
        using var cancellation = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            cancellation.Cancel();
        };

        return await MigratorApp.RunAsync(args, cancellation.Token).ConfigureAwait(false);
    }
}

/// <summary>Composition and dispatch of the tool commands.</summary>
public static class MigratorApp
{
    /// <summary>Runs one command line and returns the exit code (0 ok, 1 failed after a write may have started, 2 failed before any write).</summary>
    public static Task<int> RunAsync(string[] args, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(args);
        return RunAsync(args, new ToolEnvironment(Environment.GetEnvironmentVariable, Console.Out, Console.Error), cancellationToken);
    }

    internal static async Task<int> RunAsync(string[] args, ToolEnvironment host, CancellationToken cancellationToken)
    {
        var log = new ToolLog(host.Out);
        if (!CommandLine.TryParse(args, out var parsed, out var usageError) || parsed is null)
        {
            await host.Err.WriteLineAsync(Reporting.VsoText.Sanitize(usageError)).ConfigureAwait(false);
            await host.Err.WriteLineAsync(CommandLine.Usage).ConfigureAwait(false);
            return ExitCodes.FailedBeforeWrite;
        }

        // Guard: plan and apply open the databases. They run only in the pipeline (free serverless allowance; agents and developers never open the dev databases from here).
        if (parsed.Command is "plan" or "apply" && !string.Equals(host.GetVariable("TF_BUILD"), "True", StringComparison.OrdinalIgnoreCase))
        {
            await host.Err.WriteLineAsync($"{parsed.Command} runs only inside Azure Pipelines (TF_BUILD is not set)").ConfigureAwait(false);
            return ExitCodes.FailedBeforeWrite;
        }

        try
        {
            return await DispatchAsync(parsed, host, log, cancellationToken).ConfigureAwait(false);
        }
        catch (MigratorFailure failure)
        {
            log.Error(failure.Message);
            return failure.ExitCode;
        }
        catch (OperationCanceledException)
        {
            log.Error("cancelled");
            return ExitCodes.FailedBeforeWrite;
        }
        catch (Exception ex)
        {
            log.Error($"unexpected {ex.GetType().Name}: {ex.Message}");
            return ExitCodes.FailedAfterWrite;
        }
    }

    private static async Task<int> DispatchAsync(ParsedArgs parsed, ToolEnvironment host, ToolLog log, CancellationToken cancellationToken)
    {
        var catalog = host.Catalog ?? new EfMigrationCatalog();
        switch (parsed.Command)
        {
            case "inspect":
                return new InspectCommand(catalog, log).Run(parsed.Get("--out")!);
            case "report":
                return new ReportCommand(catalog, log).Run(parsed.Get("--base-files"), parsed.Get("--out"));
        }

        if (!DatabaseNames.TryParse(parsed.Get("--databases"), out var databases, out var error))
        {
            log.Error(error!);
            return ExitCodes.FailedBeforeWrite;
        }

        var environment = parsed.Get("--env") ?? "dev";
        var suffix = parsed.Get("--suffix")!;
        var connector = host.ConnectorFactory?.Invoke(environment, suffix)
            ?? new DatabaseConnector(environment, suffix, new WakePolicy(host.Time, log.Info));

        if (parsed.Command == "plan")
        {
            return await new PlanCommand(catalog, connector, log).RunAsync(databases, parsed.Get("--out")!, cancellationToken).ConfigureAwait(false);
        }

        var evidence = host.Evidence ?? new LazyEvidence(host.GetVariable);
        return await new ApplyCommand(catalog, connector, evidence, host.Time, log)
            .RunAsync(parsed.Get("--plan")!, parsed.Get("--approved")!, databases, parsed.Get("--record-dir"), cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>Builds the timeline reader on first use, so an expand-only run does not need the run variables and never calls the Azure DevOps API.</summary>
    private sealed class LazyEvidence : IApprovalEvidence
    {
        private readonly Func<string, string?> _getVariable;

        public LazyEvidence(Func<string, string?> getVariable)
        {
            _getVariable = getVariable;
        }

        public async Task<bool> HasApprovalAsync(CancellationToken cancellationToken)
        {
            // No redirects: the run token must go to the organisation address only.
            using var handler = new HttpClientHandler { AllowAutoRedirect = false };
            using var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(30) };
            var evidence = new AdoApprovalEvidence(
                http,
                _getVariable("COLLECTION_URI") ?? string.Empty,
                _getVariable("PROJECT_ID") ?? string.Empty,
                _getVariable("BUILD_ID") ?? string.Empty,
                _getVariable("SYSTEM_ACCESSTOKEN") ?? string.Empty);
            return await evidence.HasApprovalAsync(cancellationToken).ConfigureAwait(false);
        }
    }
}

/// <summary>What the tool runs in: environment variables, output writers, the clock and (for tests) replacements for the catalog, the connector and the evidence.</summary>
internal sealed record ToolEnvironment(
    Func<string, string?> GetVariable,
    TextWriter Out,
    TextWriter Err,
    TimeProvider? TimeOverride = null,
    IMigrationCatalog? Catalog = null,
    Func<string, string, IDatabaseConnector>? ConnectorFactory = null,
    IApprovalEvidence? Evidence = null)
{
    public TimeProvider Time => TimeOverride ?? TimeProvider.System;
}
