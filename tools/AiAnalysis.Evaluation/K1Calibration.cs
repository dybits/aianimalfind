using System.Globalization;
using System.Text;
using AiAnalysis.Application.Matching;

namespace AiAnalysis.Evaluation;

/// <summary>The outcome of a calibration: the whole grid, the chosen point (when one meets C1 to C7) and the notes for the report.</summary>
/// <param name="Grid">Every point of the floor x ceiling grid at the default conflict confidence, in grid order.</param>
/// <param name="Chosen">The chosen point with its final conflict settings, or <see langword="null"/> when no point meets every criterion.</param>
/// <param name="ConfidenceRows">The chosen floor and ceiling at each of the conflict confidences 0.7, 0.8 and 0.9.</param>
/// <param name="ConfidenceNote">How <c>MinConflictConfidence</c> was decided.</param>
/// <param name="ColourFactor">The colour factor used (0.5, or 0.7 when a penalised true pair left the top 5).</param>
/// <param name="FactorNote">Whether the factors stayed.</param>
internal sealed record K1Calibrated(IReadOnlyList<K1Row> Grid, K1Row? Chosen, IReadOnlyList<K1Row> ConfidenceRows, string ConfidenceNote, double ColourFactor, string FactorNote);

/// <summary>
/// The fixed calibration procedure of architecture 8.2: a grid of floor 0.70 to 0.85 and ceiling 0.90 to 0.97 (step 0.01), the constraints C1 to C7, the
/// objective (most true pairs shown at 80 percent or more, then top-5, then fewer unrelated pairs at 30 percent or more, then nearest to 0.75 / 0.95), then
/// <c>MinConflictConfidence</c> from {0.7, 0.8, 0.9}. No randomness and a fixed order, so two runs give the same numbers.
/// </summary>
internal static class K1Calibration
{
    public static readonly IReadOnlyList<double> Confidences = [0.7, 0.8, 0.9];

    public static K1Calibrated Calibrate(K1Data data)
    {
        ArgumentNullException.ThrowIfNull(data);

        var first = Run(data, new MatchingOptions().ColourConflictFactor);
        if (first.Chosen is { LeftTop5: true })
        {
            // Architecture 8.2 item 5: a penalised true pair left the top 5, so the colour factor is relaxed to 0.7 and the procedure runs again.
            var relaxed = Run(data, 0.7);
            return relaxed with { FactorNote = "A penalised true pair left the top 5 with the colour factor 0.5; the colour factor 0.7 was used." };
        }

        return first;
    }

    private static K1Calibrated Run(K1Data data, double colourFactor)
    {
        var grid = new List<K1Row>();
        for (var floorHundredths = 70; floorHundredths <= 85; floorHundredths++)
        {
            for (var ceilingHundredths = 90; ceilingHundredths <= 97; ceilingHundredths++)
            {
                var options = Options(floorHundredths / 100.0, ceilingHundredths / 100.0, 0.8, colourFactor);
                grid.Add(K1Evaluation.Evaluate($"{options.SimilarityFloor.ToString("0.00", CultureInfo.InvariantCulture)}/{options.SimilarityCeiling.ToString("0.00", CultureInfo.InvariantCulture)}", data, options));
            }
        }

        var chosen = grid
            .Where(row => row.AllHold)
            .OrderByDescending(row => row.TrueAtLeast80)
            .ThenByDescending(row => row.Top5Full)
            .ThenBy(row => row.UnrelatedShareAtLeast30)
            .ThenBy(row => Distance(row.Options))
            .ThenBy(row => row.Options.SimilarityFloor)
            .ThenBy(row => row.Options.SimilarityCeiling)
            .FirstOrDefault();

        if (chosen is null)
        {
            return new K1Calibrated(grid, null, [], "No grid point meets C1 to C7, so no conflict confidence was chosen.", colourFactor, "Factors unchanged (no feasible point).");
        }

        var rows = Confidences.Select(confidence => K1Evaluation.Evaluate(
            confidence.ToString("0.0", CultureInfo.InvariantCulture),
            data,
            Options(chosen.Options.SimilarityFloor, chosen.Options.SimilarityCeiling, confidence, colourFactor))).ToList();

        var penalisedCounts = rows.Select(row => row.PenalisedTrue + row.PenalisedUnrelated).Distinct().Count();
        K1Row final;
        string note;
        if (penalisedCounts == 1)
        {
            final = rows[1];
            note = "K1 has too few confident conflicts to tell the three confidences apart (the same pairs are lowered at 0.7, 0.8 and 0.9); 0.8 kept.";
        }
        else
        {
            final = rows.FirstOrDefault(row => row.AllHold) ?? rows[1];
            note = $"The lowest of 0.7, 0.8 and 0.9 that keeps C1 to C7 is {final.Options.MinConflictConfidence.ToString("0.0", CultureInfo.InvariantCulture)}.";
        }

        return new K1Calibrated(grid, final, rows, note, colourFactor, colourFactor == 0.5 ? "Factors stay 0.5 (colour) and 0.7 (size): no penalised true pair left the top 5." : "Colour factor relaxed to 0.7.");
    }

    internal static MatchingOptions Options(double floor, double ceiling, double confidence, double colourFactor) => new()
    {
        SimilarityFloor = floor,
        SimilarityCeiling = ceiling,
        MinConflictConfidence = confidence,
        ColourConflictFactor = colourFactor,
    };

    private static double Distance(MatchingOptions options) =>
        Math.Sqrt(Math.Pow(options.SimilarityFloor - 0.75, 2) + Math.Pow(options.SimilarityCeiling - 0.95, 2));

    /// <summary>The variant file of the chosen point (the members of <see cref="MatchingOptions"/> in camelCase that differ from the old scale).</summary>
    public static string VariantJson(MatchingOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        return string.Create(
            CultureInfo.InvariantCulture,
            $"{{\n  \"similarityFloor\": {options.SimilarityFloor:0.00},\n  \"similarityCeiling\": {options.SimilarityCeiling:0.00},\n  \"minConflictConfidence\": {options.MinConflictConfidence:0.0},\n  \"colourConflictFactor\": {options.ColourConflictFactor:0.0},\n  \"sizeConflictFactor\": {options.SizeConflictFactor:0.0}\n}}\n");
    }

    /// <summary>The grid as CSV (one line per point).</summary>
    public static string GridCsv(IReadOnlyList<K1Row> grid)
    {
        ArgumentNullException.ThrowIfNull(grid);

        var text = new StringBuilder();
        text.Append("floor,ceiling,all_hold,failing,top5_full,top5_cosine,true_ge80,unrelated_median_pct,unrelated_share_ge30,near_true_share_ge30,penalised_true,reported_pct,near_identical_pct\n");
        foreach (var row in grid)
        {
            text.Append(string.Create(
                CultureInfo.InvariantCulture,
                $"{row.Options.SimilarityFloor:0.00},{row.Options.SimilarityCeiling:0.00},{row.AllHold},{row.Failing.Replace(' ', '+')},{row.Top5Full:0.000},{row.Top5Cosine:0.000},{row.TrueAtLeast80},{row.UnrelatedMedianPercent:0.0},{row.UnrelatedShareAtLeast30:0.000},{row.NearTrueShareAtLeast30:0.000},{row.PenalisedTrue},{row.ReportedPercent},{row.NearIdenticalPercent}\n"));
        }

        return text.ToString();
    }
}
