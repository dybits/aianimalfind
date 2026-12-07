using System.Globalization;
using AiAnalysis.Application.Abstractions;
using AiAnalysis.Evaluation;
using AiAnalysis.Infrastructure.Embeddings;
using Azure.Identity;
using Microsoft.Extensions.Options;

namespace AiAnalysis.EmbeddingExperiment;

/// <summary>
/// The entry point of the K1 embedding experiment (FEAT-032). Exit code 0 on success, 2 on bad input (one line, no stack trace), 4 when Azure could not be
/// reached (sign in with <c>az login</c>). The only network call is the embedding request (AzureCliCredential, no key).
/// </summary>
internal static class Program
{
    internal const int Ok = 0;
    internal const int BadInput = 2;
    internal const int AzureUnavailable = 4;

    internal const string Usage =
        "Usage: AiAnalysis.EmbeddingExperiment --export <k1-export.json> --k1 <listings.json> --label <v1> [--dry-run | --endpoint <https://....openai.azure.com/> --deployment <name> --out <k1-set-v1.json> [--fixture-out <fixture.json>]] [--reported-lost <guid> --reported-found <ref>] [--show-text <ref>]";

    private static async Task<int> Main(string[] args) => await RunAsync(args, null, Console.Out, Console.Error, CancellationToken.None);

    /// <summary>Runs the tool; <paramref name="embedder"/> replaces the Azure provider in tests.</summary>
    internal static async Task<int> RunAsync(string[] args, ITextEmbeddingProvider? embedder, TextWriter output, TextWriter error, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(args);

        try
        {
            var options = Parse(args);
            if (options.Help)
            {
                output.WriteLine(Usage);
                return Ok;
            }

            var export = ExportReader.Parse(File.ReadAllText(options.ExportPath!));
            var labels = K1Files.ReadLabels(File.ReadAllText(options.K1Path!));

            ITextEmbeddingProvider? provider = null;
            if (!options.DryRun)
            {
                provider = embedder ?? Create(options);
            }

            var runner = new ExperimentRunner(provider, output);
            var (set, result) = await runner.RunAsync(export, labels, options.ReportedLost, options.ReportedFound, options.ShowText, cancellationToken);
            output.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"{result.Listings} listings; text hash equals the stored hash for {result.HashMatched} of {result.HashChecked} (checked only for text version 1); {result.EmbeddingCalls} embedding calls."));

            if (set is not null)
            {
                File.WriteAllText(options.OutPath!, LabelledSetWriter.Write(set));
                output.WriteLine("Wrote the labelled set (vectors and traits; keep it outside the repository).");
                if (options.FixtureOutPath is not null)
                {
                    File.WriteAllText(options.FixtureOutPath, K1Data.From(set, options.Label!).ToFixtureJson().ReplaceLineEndings("\n"));
                    output.WriteLine("Wrote the fixture (no id, coordinate, vector or text).");
                }
            }

            return Ok;
        }
        catch (Exception exception) when (exception is ExperimentException or LabelledSetException)
        {
            error.WriteLine("Error: " + exception.Message);
            error.WriteLine(Usage);
            return BadInput;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            error.WriteLine("Error: a file could not be read or written.");
            return BadInput;
        }
        catch (Exception exception) when (exception is Azure.RequestFailedException or AuthenticationFailedException or CredentialUnavailableException)
        {
            error.WriteLine("Error: the embedding service could not be reached (" + exception.GetType().Name + "). Sign in with 'az login' and check the endpoint and the deployment name.");
            return AzureUnavailable;
        }
    }

    private static AzureOpenAiEmbeddingProvider Create(RunOptions options)
    {
        var settings = new AzureOpenAiOptions { Endpoint = options.Endpoint, EmbeddingDeployment = options.Deployment };
        var validation = new AzureOpenAiOptionsValidator().Validate(null, settings);
        if (validation.Failed)
        {
            throw new ExperimentException("The endpoint or the deployment name is not valid.");
        }

        // The developer's own az login: no key, no Key Vault, no secret.
        return new AzureOpenAiEmbeddingProvider(Options.Create(settings), new AzureCliCredential());
    }

    private static RunOptions Parse(string[] args)
    {
        string? export = null, k1 = null, label = null, endpoint = null, deployment = null, output = null, fixtureOut = null, reportedFound = null, showText = null;
        Guid? reportedLost = null;
        var dryRun = false;
        var help = false;
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--help" or "-h":
                    help = true;
                    break;
                case "--export":
                    export = Value(args, ref i);
                    break;
                case "--k1":
                    k1 = Value(args, ref i);
                    break;
                case "--label":
                    label = Value(args, ref i);
                    break;
                case "--endpoint":
                    endpoint = Value(args, ref i);
                    break;
                case "--deployment":
                    deployment = Value(args, ref i);
                    break;
                case "--out":
                    output = Value(args, ref i);
                    break;
                case "--fixture-out":
                    fixtureOut = Value(args, ref i);
                    break;
                case "--reported-lost":
                    reportedLost = Guid.TryParse(Value(args, ref i), out var guid) ? guid : throw new ExperimentException("--reported-lost needs a GUID.");
                    break;
                case "--reported-found":
                    reportedFound = Value(args, ref i);
                    break;
                case "--show-text":
                    showText = Value(args, ref i);
                    break;
                case "--dry-run":
                    dryRun = true;
                    break;
                default:
                    throw new ExperimentException("Unknown argument.");
            }
        }

        if (!help)
        {
            if (export is null || k1 is null || label is null)
            {
                throw new ExperimentException("--export, --k1 and --label are required.");
            }

            if (!dryRun && (endpoint is null || deployment is null || output is null))
            {
                throw new ExperimentException("--endpoint, --deployment and --out are required (or use --dry-run).");
            }

            if ((reportedLost is null) != (reportedFound is null))
            {
                throw new ExperimentException("--reported-lost and --reported-found go together.");
            }
        }

        return new RunOptions(export, k1, label, endpoint, deployment, output, fixtureOut, reportedLost, reportedFound, showText, dryRun, help);
    }

    private static string Value(string[] args, ref int index) =>
        index + 1 < args.Length ? args[++index] : throw new ExperimentException("An option is missing its value.");

    private sealed record RunOptions(
        string? ExportPath,
        string? K1Path,
        string? Label,
        string? Endpoint,
        string? Deployment,
        string? OutPath,
        string? FixtureOutPath,
        Guid? ReportedLost,
        string? ReportedFound,
        string? ShowText,
        bool DryRun,
        bool Help);
}
