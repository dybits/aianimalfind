namespace AiAnalysis.Evaluation;

/// <summary>The numbers of one variant: recall at 1, 5 and 10 and the mean reciprocal rank (all 0 to 1).</summary>
internal sealed record MetricValues(int Queries, double RecallAt1, double RecallAt5, double RecallAt10, double Mrr);

/// <summary>Recall@k and MRR over the ranks of the true counterparts. A query without a rank (the filters removed the true listing) counts as rank infinity.</summary>
internal static class Metrics
{
    public static MetricValues Compute(IReadOnlyList<int?> ranks)
    {
        ArgumentNullException.ThrowIfNull(ranks);

        if (ranks.Count == 0)
        {
            return new MetricValues(0, 0, 0, 0, 0);
        }

        double Recall(int k) => ranks.Count(rank => rank is { } value && value <= k) / (double)ranks.Count;

        var mrr = ranks.Sum(rank => rank is { } value ? 1.0 / value : 0) / ranks.Count;
        return new MetricValues(ranks.Count, Recall(1), Recall(5), Recall(10), mrr);
    }
}
