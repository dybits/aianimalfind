using System.Globalization;
using System.Text;

namespace AiAnalysis.Evaluation;

/// <summary>The result table of a run (text for the console, CSV for a spreadsheet). Numbers only: no id, no vector, no place.</summary>
internal static class ReportWriter
{
    public static string Table(IReadOnlyList<(string Variant, MetricValues Values)> results)
    {
        ArgumentNullException.ThrowIfNull(results);

        var width = Math.Max("variant".Length, results.Count == 0 ? 0 : results.Max(entry => entry.Variant.Length));
        var text = new StringBuilder();
        text.AppendLine(string.Create(CultureInfo.InvariantCulture, $"{"variant".PadRight(width)}  {"queries",7}  {"recall@1",8}  {"recall@5",8}  {"recall@10",9}  {"MRR",6}"));
        foreach (var (variant, values) in results)
        {
            text.AppendLine(string.Create(
                CultureInfo.InvariantCulture,
                $"{variant.PadRight(width)}  {values.Queries,7}  {values.RecallAt1,8:0.000}  {values.RecallAt5,8:0.000}  {values.RecallAt10,9:0.000}  {values.Mrr,6:0.000}"));
        }

        return text.ToString();
    }

    public static string Csv(IReadOnlyList<(string Variant, MetricValues Values)> results)
    {
        ArgumentNullException.ThrowIfNull(results);

        var text = new StringBuilder();
        text.AppendLine("variant,queries,recall_at_1,recall_at_5,recall_at_10,mrr");
        foreach (var (variant, values) in results)
        {
            text.AppendLine(string.Create(
                CultureInfo.InvariantCulture,
                $"{Escape(variant)},{values.Queries},{values.RecallAt1:0.000},{values.RecallAt5:0.000},{values.RecallAt10:0.000},{values.Mrr:0.000}"));
        }

        return text.ToString();
    }

    private static string Escape(string value) => value.Contains(',', StringComparison.Ordinal) || value.Contains('"', StringComparison.Ordinal)
        ? "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\""
        : value;
}
