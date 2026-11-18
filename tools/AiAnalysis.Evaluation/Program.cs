using System.Globalization;

namespace AiAnalysis.Evaluation;

/// <summary>
/// The entry point of the offline evaluation (FEAT-017 US-12). Arguments: <c>--set file.json</c> or <c>--synthetic n [--seed s]</c>, optional
/// <c>--variant file.json</c> (a custom variant named after the file), <c>--csv out.csv</c>, <c>--help</c>. Exit code 0 on success, 2 on bad input
/// (one line, no stack trace). It reads no Azure resource and opens no network connection.
/// </summary>
internal static class Program
{
    internal const int Ok = 0;
    internal const int BadInput = 2;

    internal const string Usage =
        "Usage: AiAnalysis.Evaluation (--set <labelled-set.json> | --synthetic <pairs> [--seed <n>]) [--variant <settings.json>] [--csv <out.csv>]";

    private static int Main(string[] args) => Run(args, Console.Out, Console.Error);

    /// <summary>Runs the tool with the given streams (testable without a process).</summary>
    internal static int Run(string[] args, TextWriter output, TextWriter error)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);

        try
        {
            var options = Parse(args);
            if (options.Help)
            {
                output.WriteLine(Usage);
                return Ok;
            }

            var set = options.SetPath is not null
                ? LabelledSet.Load(options.SetPath)
                : SyntheticSet.Generate(options.SyntheticPairs!.Value, options.Seed);

            var variants = new List<Variant>(Variants.BuiltIn());
            if (options.VariantPath is not null)
            {
                string json;
                try
                {
                    json = File.ReadAllText(options.VariantPath);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    throw new LabelledSetException("The variant file could not be read.");
                }

                variants.Add(Variants.Parse(Path.GetFileNameWithoutExtension(options.VariantPath), json));
            }

            var results = variants.Select(variant => (variant.Name, Metrics.Compute(Ranking.Rank(set, variant)))).ToList();
            output.Write(ReportWriter.Table(results));
            if (options.CsvPath is not null)
            {
                try
                {
                    File.WriteAllText(options.CsvPath, ReportWriter.Csv(results));
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    throw new LabelledSetException("The CSV file could not be written.");
                }
            }

            return Ok;
        }
        catch (LabelledSetException exception)
        {
            error.WriteLine("Error: " + exception.Message);
            error.WriteLine(Usage);
            return BadInput;
        }
    }

    private static Options Parse(string[] args)
    {
        string? set = null;
        int? synthetic = null;
        var seed = 1;
        string? variant = null;
        string? csv = null;
        var help = false;

        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--help" or "-h":
                    help = true;
                    break;
                case "--set":
                    set = Value(args, ref i);
                    break;
                case "--synthetic":
                    synthetic = Number(Value(args, ref i), "--synthetic");
                    break;
                case "--seed":
                    seed = Number(Value(args, ref i), "--seed");
                    break;
                case "--variant":
                    variant = Value(args, ref i);
                    break;
                case "--csv":
                    csv = Value(args, ref i);
                    break;
                default:
                    throw new LabelledSetException("Unknown argument.");
            }
        }

        if (!help && (set is null) == (synthetic is null))
        {
            throw new LabelledSetException("Give exactly one of --set and --synthetic.");
        }

        return new Options(set, synthetic, seed, variant, csv, help);
    }

    private static string Value(string[] args, ref int index)
    {
        if (index + 1 >= args.Length)
        {
            throw new LabelledSetException("An option is missing its value.");
        }

        return args[++index];
    }

    private static int Number(string text, string option) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var value) ? value : throw new LabelledSetException($"{option} needs a whole number.");

    private sealed record Options(string? SetPath, int? SyntheticPairs, int Seed, string? VariantPath, string? CsvPath, bool Help);
}
