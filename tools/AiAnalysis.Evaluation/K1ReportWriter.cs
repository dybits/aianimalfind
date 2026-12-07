using System.Globalization;
using System.Text;
using AiAnalysis.Application.Matching;

namespace AiAnalysis.Evaluation;

/// <summary>The text report of a K1 run (numbers and labels only: no id, no vector, no place, no text).</summary>
internal static class K1ReportWriter
{
    public static string Report(K1Data data, IReadOnlyList<K1Row> rows, K1Calibrated? calibrated)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(rows);

        var text = new StringBuilder();
        text.Append(string.Create(CultureInfo.InvariantCulture, $"K1 variant {data.Variant} (embedding text version {data.TextVersion}): {rows[0].TruePairs} true pairs, {rows[0].UnrelatedPairs} unrelated pairs\n"));
        text.Append(Separation(data));
        text.Append('\n');
        text.Append(Header());
        foreach (var row in rows)
        {
            text.Append(Line(row));
        }

        foreach (var row in rows)
        {
            text.Append('\n').Append(Detail(row, data));
        }

        if (calibrated is not null)
        {
            text.Append('\n').Append(Calibration(calibrated));
        }

        return text.ToString();
    }

    private static string Separation(K1Data data)
    {
        var trues = data.Pairs.Where(pair => pair.IsTrue).Select(pair => pair.Cosine).ToList();
        var wrongs = data.Pairs.Where(pair => !pair.IsTrue).Select(pair => pair.Cosine).ToList();
        return string.Create(
            CultureInfo.InvariantCulture,
            $"cosine true  : min {trues.Min():0.000}  median {K1Evaluation.Percentile(trues, 0.5):0.000}  max {trues.Max():0.000}\ncosine wrong : min {wrongs.Min():0.000}  median {K1Evaluation.Percentile(wrongs, 0.5):0.000}  p90 {K1Evaluation.Percentile(wrongs, 0.9):0.000}  max {wrongs.Max():0.000}\n");
    }

    private static string Header() =>
        "row           floor ceil  conf   AUC    gap   top5cos top5full true>=80  unrel.med  unrel>=30  reported  cos.97  penT penU  criteria\n";

    private static string Line(K1Row row) => string.Create(
        CultureInfo.InvariantCulture,
        $"{row.Name,-12} {row.Options.SimilarityFloor,6:0.00} {row.Options.SimilarityCeiling,4:0.00} {row.Options.MinConflictConfidence,5:0.0} {row.Auc,6:0.000} {row.Gap,6:0.000} {row.Top5Cosine,7:0.000} {row.Top5Full,8:0.000} {row.TrueAtLeast80,8} {row.UnrelatedMedianPercent,10:0.0} {row.UnrelatedShareAtLeast30,10:0.000} {row.ReportedPercent,8}% {row.NearIdenticalPercent,6}% {row.PenalisedTrue,5} {row.PenalisedUnrelated,4}  {(row.AllHold ? "C1-C7 hold" : "fails " + row.Failing)}\n");

    private static string Detail(K1Row row, K1Data data)
    {
        var (line, kept) = K1Evaluation.EmailLine(data, row.Options);
        return string.Create(
            CultureInfo.InvariantCulture,
            $"[{row.Name}] tiers true {Tiers(row.TrueTiers)}; unrelated {Tiers(row.UnrelatedTiers)}; near true pairs shown >=30: {row.NearTrueShareAtLeast30:0.000} of {row.NearTrueCount}; penalised: true {row.PenalisedTrue}, unrelated {row.PenalisedUnrelated} (with a distractor {row.PenalisedDistractors}); reported pair {row.ReportedPercent}%, similar reason: {row.ReportedHasSimilar}; e-mail line: {(line is null ? "none found" : (kept ? $"keep {line}" : $"{line}"))}\n");
    }

    private static string Tiers(TierCounts tiers) => $"[>=30: {tiers.AtLeast30}, 20-29: {tiers.From20}, 10-19: {tiers.From10}, 5-9: {tiers.From5}, <5: {tiers.Below5}]";

    private static string Calibration(K1Calibrated calibrated)
    {
        var text = new StringBuilder();
        var feasible = calibrated.Grid.Count(row => row.AllHold);
        text.Append(string.Create(CultureInfo.InvariantCulture, $"calibration grid: {calibrated.Grid.Count} points, {feasible} meet C1 to C7\n"));
        if (calibrated.Chosen is null)
        {
            text.Append("NO FEASIBLE POINT: no floor/ceiling of the grid meets C1 to C7. Nothing is chosen. Best points by number of failing criteria:\n");
            text.Append(Header());
            foreach (var row in calibrated.Grid.OrderBy(row => row.Failing.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length).ThenByDescending(row => row.Top5Full).ThenBy(row => row.Options.SimilarityFloor).ThenBy(row => row.Options.SimilarityCeiling).Take(10))
            {
                text.Append(Line(row));
            }

            return text.ToString();
        }

        var chosen = calibrated.Chosen;
        text.Append(string.Create(CultureInfo.InvariantCulture, $"chosen: floor {chosen.Options.SimilarityFloor:0.00}, ceiling {chosen.Options.SimilarityCeiling:0.00}, MinConflictConfidence {chosen.Options.MinConflictConfidence:0.0}, colour factor {chosen.Options.ColourConflictFactor:0.0}, size factor {chosen.Options.SizeConflictFactor:0.0}\n"));
        text.Append(calibrated.ConfidenceNote).Append('\n').Append(calibrated.FactorNote).Append('\n');
        text.Append("conflict confidence at the chosen floor/ceiling:\n").Append(Header());
        foreach (var row in calibrated.ConfidenceRows)
        {
            text.Append(Line(row));
        }

        text.Append("neighbourhood of the chosen point (floor x ceiling, shown: criteria / true>=80 / top5full):\n");
        foreach (var floor in new[] { chosen.Options.SimilarityFloor - 0.01, chosen.Options.SimilarityFloor, chosen.Options.SimilarityFloor + 0.01 })
        {
            var cells = new List<string>();
            foreach (var ceiling in new[] { chosen.Options.SimilarityCeiling - 0.01, chosen.Options.SimilarityCeiling, chosen.Options.SimilarityCeiling + 0.01 })
            {
                var row = calibrated.Grid.FirstOrDefault(entry => Math.Abs(entry.Options.SimilarityFloor - floor) < 1e-9 && Math.Abs(entry.Options.SimilarityCeiling - ceiling) < 1e-9);
                cells.Add(row is null ? "      -      " : string.Create(CultureInfo.InvariantCulture, $"{(row.AllHold ? "ok" : row.Failing.Replace(' ', '+')),-9} {row.TrueAtLeast80,2} {row.Top5Full:0.00}"));
            }

            text.Append(string.Create(CultureInfo.InvariantCulture, $"  {floor:0.00}:  ")).Append(string.Join(" | ", cells)).Append('\n');
        }

        return text.ToString();
    }
}
