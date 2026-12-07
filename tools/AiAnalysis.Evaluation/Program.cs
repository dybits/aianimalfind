using System.Globalization;

namespace AiAnalysis.Evaluation;

/// <summary>
/// The entry point of the offline evaluation (FEAT-017 US-12). Arguments: <c>--set file.json</c> or <c>--synthetic n [--seed s]</c>, optional
/// <c>--variant file.json</c> (a custom variant named after the file), <c>--csv out.csv</c>, <c>--help</c>. FEAT-032 adds the K1 mode: <c>--fixture file</c>
/// (or a set with traits), <c>--report</c>, <c>--calibrate</c>, <c>--variant-out</c> and <c>--fixture-out</c>. Exit code 0 on success, 2 on bad input
/// (one line, no stack trace). It reads no Azure resource and opens no network connection.
/// </summary>
internal static class Program
{
    internal const int Ok = 0;
    internal const int BadInput = 2;

    /// <summary>The calibration ran, but no grid point meets C1 to C7 (the table is printed; nothing is chosen).</summary>
    internal const int NoFeasiblePoint = 3;

    internal const string Usage =
        "Usage: AiAnalysis.Evaluation (--set <labelled-set.json> | --synthetic <pairs> [--seed <n>] | --fixture <k1-fixture.json>) [--variant <settings.json>] [--csv <out.csv>] [--report] [--calibrate [--variant-out <settings.json>]] [--fixture-out <k1-fixture.json> [--label <v1>]]";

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

            if (options.K1Mode)
            {
                return RunK1(options, output);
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

    /// <summary>The K1 mode (FEAT-032): the report of the old scale and a variant, the calibration grid, the variant and the fixture files.</summary>
    private static int RunK1(Options options, TextWriter output)
    {
        K1Data data;
        if (options.FixturePath is not null)
        {
            data = K1Data.FromFixtureJson(ReadText(options.FixturePath, "The fixture file could not be read."));
        }
        else if (options.SetPath is not null)
        {
            var set = LabelledSet.Load(options.SetPath);
            data = K1Data.From(set, options.Label ?? "set");
        }
        else
        {
            throw new LabelledSetException("The K1 mode needs --set or --fixture.");
        }

        if (options.FixtureOutPath is not null)
        {
            WriteText(options.FixtureOutPath, data.ToFixtureJson().ReplaceLineEndings("\n"), "The fixture file could not be written.");
        }

        var rows = new List<K1Row> { K1Evaluation.Evaluate("old", data, K1Evaluation.OldDefaults()) };
        if (options.VariantPath is not null)
        {
            var variant = Variants.Parse(Path.GetFileNameWithoutExtension(options.VariantPath), ReadText(options.VariantPath, "The variant file could not be read."));
            rows.Add(K1Evaluation.Evaluate(variant.Name, data, variant.Options));
        }

        K1Calibrated? calibrated = null;
        if (options.Calibrate)
        {
            calibrated = K1Calibration.Calibrate(data);
            if (calibrated.Chosen is { } chosen)
            {
                rows.Add(chosen with { Name = "chosen" });
                if (options.VariantOutPath is not null)
                {
                    WriteText(options.VariantOutPath, K1Calibration.VariantJson(chosen.Options).ReplaceLineEndings("\n"), "The variant file could not be written.");
                }
            }
        }

        output.Write(K1ReportWriter.Report(data, rows, calibrated));
        if (options.CsvPath is not null)
        {
            WriteText(options.CsvPath, K1Calibration.GridCsv(calibrated?.Grid ?? rows), "The CSV file could not be written.");
        }

        return calibrated is { Chosen: null } ? NoFeasiblePoint : Ok;
    }

    private static string ReadText(string path, string failure)
    {
        try
        {
            return File.ReadAllText(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new LabelledSetException(failure);
        }
    }

    private static void WriteText(string path, string text, string failure)
    {
        try
        {
            File.WriteAllText(path, text);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new LabelledSetException(failure);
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
        string? fixture = null;
        string? fixtureOut = null;
        string? variantOut = null;
        string? label = null;
        var report = false;
        var calibrate = false;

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
                case "--fixture":
                    fixture = Value(args, ref i);
                    break;
                case "--fixture-out":
                    fixtureOut = Value(args, ref i);
                    break;
                case "--variant-out":
                    variantOut = Value(args, ref i);
                    break;
                case "--label":
                    label = Value(args, ref i);
                    break;
                case "--report":
                    report = true;
                    break;
                case "--calibrate":
                    calibrate = true;
                    break;
                default:
                    throw new LabelledSetException("Unknown argument.");
            }
        }

        var k1 = report || calibrate || fixture is not null || fixtureOut is not null;
        if (!help && !k1 && (set is null) == (synthetic is null))
        {
            throw new LabelledSetException("Give exactly one of --set and --synthetic.");
        }

        if (!help && k1 && (synthetic is not null || (set is null) == (fixture is null)))
        {
            throw new LabelledSetException("The K1 mode needs exactly one of --set and --fixture (and no --synthetic).");
        }

        if (variantOut is not null && !calibrate)
        {
            throw new LabelledSetException("--variant-out needs --calibrate.");
        }

        return new Options(set, synthetic, seed, variant, csv, help, fixture, fixtureOut, variantOut, label, report, calibrate);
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

    private sealed record Options(
        string? SetPath,
        int? SyntheticPairs,
        int Seed,
        string? VariantPath,
        string? CsvPath,
        bool Help,
        string? FixturePath,
        string? FixtureOutPath,
        string? VariantOutPath,
        string? Label,
        bool Report,
        bool Calibrate)
    {
        public bool K1Mode => Report || Calibrate || FixturePath is not null || FixtureOutPath is not null;
    }
}
