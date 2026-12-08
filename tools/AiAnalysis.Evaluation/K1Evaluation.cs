using AiAnalysis.Application.Matching;
using AiAnalysis.Domain;
using AIAnimalFind.Contracts.Ai;

namespace AiAnalysis.Evaluation;

/// <summary>How many pairs fall in each display tier (FEAT-022 borders 30, 20, 10 and 5 percent; the last entry is below 5).</summary>
/// <param name="AtLeast30">Tier 0.</param>
/// <param name="From20">20 to 29 percent.</param>
/// <param name="From10">10 to 19 percent.</param>
/// <param name="From5">5 to 9 percent.</param>
/// <param name="Below5">Below 5 percent (never shown).</param>
internal sealed record TierCounts(int AtLeast30, int From20, int From10, int From5, int Below5)
{
    public int Total => AtLeast30 + From20 + From10 + From5 + Below5;
}

/// <summary>The settings a calibration chooses: the similarity scale and the conflict settings. A value, so two evaluations can be compared for equality.</summary>
internal sealed record K1Scale(double Floor, double Ceiling, double Confidence, double ColourFactor, double SizeFactor)
{
    public static K1Scale Of(MatchingOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        return new K1Scale(options.SimilarityFloor, options.SimilarityCeiling, options.MinConflictConfidence, options.ColourConflictFactor, options.SizeConflictFactor);
    }

    /// <summary>The options: the shipped defaults with this scale and these conflict settings.</summary>
    public MatchingOptions ToOptions() => new()
    {
        SimilarityFloor = Floor,
        SimilarityCeiling = Ceiling,
        MinConflictConfidence = Confidence,
        ColourConflictFactor = ColourFactor,
        SizeConflictFactor = SizeFactor,
    };
}

/// <summary>The numbers of one scale (floor, ceiling and conflict settings) on the K1 data, and the pass or fail of the criteria C1 to C7 (architecture 8.2).</summary>
internal sealed record K1Row(
    string Name,
    K1Scale Scale,
    int TruePairs,
    int UnrelatedPairs,
    double Auc,
    double Gap,
    double Top5Cosine,
    double Top5Full,
    int TrueAtLeast80,
    TierCounts TrueTiers,
    TierCounts UnrelatedTiers,
    double UnrelatedMedianPercent,
    double UnrelatedShareAtLeast30,
    double NearTrueShareAtLeast30,
    int NearTrueCount,
    int PenalisedTrue,
    int PenalisedUnrelated,
    int PenalisedDistractors,
    int? ReportedPercent,
    bool ReportedHasSimilar,
    int NearIdenticalPercent,
    bool LeftTop5)
{
    /// <summary>The options of the scale.</summary>
    public MatchingOptions Options => Scale.ToOptions();

    public bool C1 => Top5Full >= 0.85;

    public bool C2 => UnrelatedMedianPercent <= 10;

    public bool C3 => UnrelatedShareAtLeast30 < 0.10;

    public bool C4 => ReportedPercent is { } percent && percent < 30 && !ReportedHasSimilar;

    public bool C5 => NearIdenticalPercent >= 90;

    public bool C6 => PenalisedTrue <= 1;

    public bool C7 => NearTrueCount > 0 && NearTrueShareAtLeast30 >= 0.70;

    /// <summary>Whether every criterion holds (a point that is not feasible is never shipped).</summary>
    public bool AllHold => C1 && C2 && C3 && C4 && C5 && C6 && C7;

    /// <summary>The criteria that fail, as text (<c>C2 C3</c>), or empty.</summary>
    public string Failing => string.Join(' ', new[] { (C1, "C1"), (C2, "C2"), (C3, "C3"), (C4, "C4"), (C5, "C5"), (C6, "C6"), (C7, "C7") }.Where(entry => !entry.Item1).Select(entry => entry.Item2));
}

/// <summary>
/// The K1 evaluation (FEAT-032, ADR-0042, architecture 8.2): scores every pair of the K1 data with the code of the service (<see cref="HybridScorer"/>,
/// <see cref="TraitConflicts"/>) and measures separation, ranking, the shown percentages and the criteria C1 to C7. Deterministic: no randomness, fixed order.
/// </summary>
internal static class K1Evaluation
{
    /// <summary>The reported live pair when the set does not name one: the cosine, distance and age of the reported Lost listing against its Found candidate and their traits (status.md).</summary>
    private static readonly (double Cosine, int Metres, int Days) _reportedFallback = (0.771, 319, 1);

    /// <summary>The FEAT-022 display percentage of a score (same rounding as the match card).</summary>
    public static int PercentOf(double score) => (int)Math.Round(score * 100, MidpointRounding.AwayFromZero);

    /// <summary>Evaluates one scale.</summary>
    public static K1Row Evaluate(string name, K1Data data, MatchingOptions options)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(options);

        var traits = data.Listings.ToDictionary(listing => listing.Ref, listing => listing.Traits, StringComparer.Ordinal);
        var distractors = data.Listings.Where(listing => listing.Kind == ListingKind.Found && listing.Ref.StartsWith('D')).Select(listing => listing.Ref).ToHashSet(StringComparer.Ordinal);

        var scored = data.Pairs.Select(pair =>
        {
            var conflict = TraitConflicts.Evaluate(traits[pair.Lost], traits[pair.Found], options);
            var parts = HybridScorer.Score(1 - pair.Cosine, pair.Metres, pair.Days, options, conflict);
            var plain = HybridScorer.Score(1 - pair.Cosine, pair.Metres, pair.Days, options);
            return new Scored(pair, parts, plain, conflict, PercentOf(parts.Score));
        }).ToList();

        var trues = scored.Where(item => item.Pair.IsTrue).ToList();
        var unrelated = scored.Where(item => !item.Pair.IsTrue).ToList();

        var trueCosines = trues.Select(item => item.Pair.Cosine).ToList();
        var wrongCosines = unrelated.Select(item => item.Pair.Cosine).ToList();
        var auc = Auc(trueCosines, wrongCosines);
        var gap = Percentile(trueCosines, 0.5) - Percentile(wrongCosines, 0.9);

        var (top5Cosine, top5Full, leftTop5) = TopFive(scored, options);

        var unrelatedPercents = unrelated.Select(item => (double)item.Percent).ToList();
        var near = trues.Where(item => item.Pair.Metres <= 5_000 && Math.Abs(item.Pair.Days) <= 3).ToList();

        var reported = data.Reported is { } named
            ? ReportedOf(named, traits, options)
            : ReportedOf(new K1Pair("reported-lost", "reported-found", _reportedFallback.Cosine, _reportedFallback.Metres, _reportedFallback.Days, false), ReportedTraits(), options);

        var nearIdentical = HybridScorer.Score(1 - 0.97, 500, 1, options);

        return new K1Row(
            name,
            K1Scale.Of(options),
            trues.Count,
            unrelated.Count,
            auc,
            gap,
            top5Cosine,
            top5Full,
            trues.Count(item => item.Percent >= 80),
            Tiers(trues),
            Tiers(unrelated),
            Percentile(unrelatedPercents, 0.5),
            unrelated.Count == 0 ? 0 : unrelated.Count(item => item.Percent >= 30) / (double)unrelated.Count,
            near.Count == 0 ? 0 : near.Count(item => item.Percent >= 30) / (double)near.Count,
            near.Count,
            trues.Count(item => item.Conflict.Any),
            unrelated.Count(item => item.Conflict.Any),
            unrelated.Count(item => item.Conflict.Any && distractors.Contains(item.Pair.Found)),
            reported.Percent,
            reported.HasSimilar,
            PercentOf(nearIdentical.Score),
            leftTop5);
    }

    /// <summary>The pre-FEAT-032 scale: floor 0.30, ceiling 0.90 and no trait penalty (the baseline row).</summary>
    public static MatchingOptions OldDefaults() => new() { SimilarityFloor = 0.30, SimilarityCeiling = 0.90, ColourConflictFactor = 1, SizeConflictFactor = 1 };

    private static (int? Percent, bool HasSimilar) ReportedOf(K1Pair pair, IReadOnlyDictionary<string, ConflictTraits> traits, MatchingOptions options) =>
        ReportedOf(pair, (traits.GetValueOrDefault(pair.Lost, ConflictTraits.None), traits.GetValueOrDefault(pair.Found, ConflictTraits.None)), options);

    private static (int? Percent, bool HasSimilar) ReportedOf(K1Pair pair, (ConflictTraits Lost, ConflictTraits Found) traits, MatchingOptions options)
    {
        var conflict = TraitConflicts.Evaluate(traits.Lost, traits.Found, options);
        var parts = HybridScorer.Score(1 - pair.Cosine, pair.Metres, pair.Days, options, conflict);
        var codes = ReasonCodes.Of(parts, pair.Metres, pair.Days);
        return (PercentOf(parts.Score), codes.Contains(MatchReasonCodes.SimilarAppearance) || codes.Contains(MatchReasonCodes.VerySimilarAppearance));
    }

    private static (ConflictTraits Lost, ConflictTraits Found) ReportedTraits() => (
        new ConflictTraits(AnimalSize.Small, 0.9, [new ColourTrait("white", 0.97)]),
        new ConflictTraits(AnimalSize.Medium, 0.9, [new ColourTrait("reddish brown", 0.85), new ColourTrait("white", 0.7), new ColourTrait("tan", 0.5)]));

    private sealed record Scored(K1Pair Pair, ScoreParts Parts, ScoreParts Plain, TraitConflict Conflict, int Percent);

    /// <summary>Top-5 hit rates over the labelled Lost listings, by cosine only and by the full stored score; and whether a penalised true pair left the top 5.</summary>
    private static (double Cosine, double Full, bool LeftTop5) TopFive(List<Scored> scored, MatchingOptions options)
    {
        var rank = RankParameters.From(options);
        var queries = scored.Where(item => item.Pair.IsTrue).Select(item => item.Pair.Lost).Distinct(StringComparer.Ordinal).ToList();
        var hitsCosine = 0;
        var hitsFull = 0;
        var left = false;
        foreach (var lost in queries)
        {
            var candidates = scored.Where(item => item.Pair.Lost == lost).ToList();
            var truePair = candidates.Single(item => item.Pair.IsTrue);

            var byCosine = candidates.OrderByDescending(item => item.Pair.Cosine).ThenBy(item => item.Pair.Found, StringComparer.Ordinal).ToList();
            if (byCosine.IndexOf(truePair) < 5)
            {
                hitsCosine++;
            }

            // The service stores a pair when its rounded score reaches the stored minimum; the SQL rank (unpenalised) is the upper bound of that.
            bool Stored(Scored item) => HybridScorer.IsStored(item.Parts.Score, options)
                && rank.RankScore(1 - item.Pair.Cosine, item.Pair.Metres, item.Pair.Days) >= rank.MinRankScore;
            var ordered = candidates.Where(Stored).OrderByDescending(item => item.Parts.Score).ThenBy(item => item.Pair.Found, StringComparer.Ordinal).ToList();
            var position = ordered.IndexOf(truePair);
            if (position is >= 0 and < 5)
            {
                hitsFull++;
            }

            if (truePair.Conflict.Any && (position is < 0 or >= 5))
            {
                var unpenalised = candidates
                    .Select(item => (item, score: item.Plain.Score))
                    .Where(entry => HybridScorer.IsStored(entry.score, options))
                    .OrderByDescending(entry => entry.score)
                    .ThenBy(entry => entry.item.Pair.Found, StringComparer.Ordinal)
                    .Select(entry => entry.item)
                    .ToList();
                left |= unpenalised.IndexOf(truePair) is >= 0 and < 5;
            }
        }

        return (hitsCosine / (double)queries.Count, hitsFull / (double)queries.Count, left);
    }

    private static TierCounts Tiers(List<Scored> items) => new(
        items.Count(item => item.Percent >= 30),
        items.Count(item => item.Percent is >= 20 and < 30),
        items.Count(item => item.Percent is >= 10 and < 20),
        items.Count(item => item.Percent is >= 5 and < 10),
        items.Count(item => item.Percent < 5));

    /// <summary>The share of (true, wrong) cosine pairs in which the true one is higher (a tie counts one half).</summary>
    internal static double Auc(IReadOnlyList<double> positives, IReadOnlyList<double> negatives)
    {
        if (positives.Count == 0 || negatives.Count == 0)
        {
            return 0;
        }

        double wins = 0;
        foreach (var positive in positives)
        {
            foreach (var negative in negatives)
            {
                wins += positive > negative ? 1 : positive == negative ? 0.5 : 0;
            }
        }

        return wins / ((double)positives.Count * negatives.Count);
    }

    /// <summary>The percentile by linear interpolation between the closest ranks (the usual "type 7"); 0 for an empty list.</summary>
    internal static double Percentile(IReadOnlyList<double> values, double fraction)
    {
        if (values.Count == 0)
        {
            return 0;
        }

        var sorted = values.Order().ToList();
        var position = (sorted.Count - 1) * fraction;
        var lower = (int)Math.Floor(position);
        var upper = (int)Math.Ceiling(position);
        return sorted[lower] + ((sorted[upper] - sorted[lower]) * (position - lower));
    }

    /// <summary>
    /// The e-mail line rule (architecture 8.2 item 7): keep 80 when at least 10 of the true pairs reach it; otherwise the highest multiple of 5 in
    /// [50, 80) that at least 10 true pairs reach and at most 2 percent of the unrelated pairs reach; <see langword="null"/> when there is none.
    /// </summary>
    public static (int? Line, bool Kept) EmailLine(K1Data data, MatchingOptions options)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(options);

        var traits = data.Listings.ToDictionary(listing => listing.Ref, listing => listing.Traits, StringComparer.Ordinal);
        var percents = data.Pairs.Select(pair =>
        {
            var conflict = TraitConflicts.Evaluate(traits[pair.Lost], traits[pair.Found], options);
            return (pair.IsTrue, Percent: PercentOf(HybridScorer.Score(1 - pair.Cosine, pair.Metres, pair.Days, options, conflict).Score));
        }).ToList();

        var trueReaching = percents.Count(entry => entry.IsTrue && entry.Percent >= 80);
        if (trueReaching >= 10)
        {
            return (80, true);
        }

        var unrelated = percents.Where(entry => !entry.IsTrue).ToList();
        for (var line = 75; line >= 50; line -= 5)
        {
            if (percents.Count(entry => entry.IsTrue && entry.Percent >= line) >= 10
                && unrelated.Count(entry => entry.Percent >= line) <= unrelated.Count * 0.02)
            {
                return (line, false);
            }
        }

        return (null, false);
    }
}
