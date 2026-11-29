namespace AiAnalysis.Application.Matching;

/// <summary>
/// The search bound derived from the score settings (ADR-0034, pure). It is not a business limit: it is the distance and the date gap at which
/// even a perfect appearance multiplied by that one factor alone falls below the stored minimum, so no storable pair can lie outside it. It only
/// keeps the SQL on its indexes.
/// </summary>
public static class MatchBound
{
    /// <summary>Half the earth's circumference in metres: no pair is farther apart.</summary>
    public const double MaxRadiusMetres = 20_040_000;

    /// <summary>The widest date bound that is accepted (protects <c>DATEADD</c> and keeps the scan sane).</summary>
    public const int MaxDays = 3_650;

    /// <summary>The rounding margin: a score of 0.0495 rounds to 0.050 and is stored, so the bound uses the minimum minus 0.0005.</summary>
    public const double RoundingMargin = 0.0005;

    /// <summary>The radius in metres, the days a Found date may lie after the Lost date and the days it may lie before it.</summary>
    public static (double RadiusMetres, int DaysAfterLost, int DaysBeforeLost) For(MatchingOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var logTarget = Math.Log(options.StoredMinScore - RoundingMargin);
        var radiusKm = Math.Ceiling(options.DistanceStepKm * logTarget / Math.Log(1 - options.DistanceLossPerStep));
        var radiusMetres = Math.Min(radiusKm * 1000, MaxRadiusMetres);
        var after = Math.Ceiling(options.LateStepDays * logTarget / Math.Log(1 - options.LateLossPerStep));
        var before = Math.Ceiling(options.EarlyHalfLifeDays * logTarget / Math.Log(0.5));
        return (radiusMetres, (int)Math.Min(after, int.MaxValue), (int)Math.Min(before, int.MaxValue));
    }
}

/// <summary>
/// The numbers the SQL ranking needs, computed in one place from the options so the C# scorer, the statement and their tests share one source
/// (ADR-0034, architecture risk 9.1). <see cref="RankScore"/> is the C# mirror of the SQL <c>RankScore</c> (unrounded); the stored score is
/// always the rounded <see cref="HybridScorer"/> value.
/// </summary>
/// <param name="SimFloor">Cosine similarity that counts as 0 appearance.</param>
/// <param name="SimRange">Ceiling minus floor.</param>
/// <param name="GeoLnPerMetre">ln(1 - loss) / (step km x 1000): the distance factor is exp(this x metres).</param>
/// <param name="LateLnPerDay">ln(1 - loss) / step days, for a Found date on or after the Lost date.</param>
/// <param name="EarlyLnPerDay">ln 0.5 / half life days, for a Found date before the Lost date (applied to the absolute gap).</param>
/// <param name="MinRankScore">The stored minimum minus the rounding margin.</param>
public sealed record RankParameters(double SimFloor, double SimRange, double GeoLnPerMetre, double LateLnPerDay, double EarlyLnPerDay, double MinRankScore)
{
    /// <summary>The parameters of valid options.</summary>
    public static RankParameters From(MatchingOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        return new RankParameters(
            options.SimilarityFloor,
            options.SimilarityCeiling - options.SimilarityFloor,
            Math.Log(1 - options.DistanceLossPerStep) / (options.DistanceStepKm * 1000),
            Math.Log(1 - options.LateLossPerStep) / options.LateStepDays,
            Math.Log(0.5) / options.EarlyHalfLifeDays,
            options.StoredMinScore - MatchBound.RoundingMargin);
    }

    /// <summary>The unrounded score the SQL computes: appearance x distance factor x time factor.</summary>
    public double RankScore(double cosineDistance, double distanceMetres, double daysFoundMinusLost)
    {
        var appearance = Math.Clamp((1 - cosineDistance - SimFloor) / SimRange, 0, 1);
        var geo = Math.Exp(GeoLnPerMetre * Math.Max(0, distanceMetres));
        var time = Math.Exp(daysFoundMinusLost >= 0 ? LateLnPerDay * daysFoundMinusLost : EarlyLnPerDay * -daysFoundMinusLost);
        return appearance * geo * time;
    }
}
