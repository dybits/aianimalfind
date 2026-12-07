using Microsoft.Extensions.Options;

namespace AiAnalysis.Application.Matching;

/// <summary>
/// The settings of the vector matching (FEAT-017, ADR-0018 as amended, ADR-0034), bound from the <c>Matching</c> section. Contains no secret.
/// Changing a value changes only what is stored from the next run of a listing on; the stored pairs are derived data. The score is
/// <c>appearance x distance factor x time factor x trait-conflict factor</c> (FEAT-032, ADR-0042); there is no hard radius or date window: the search bound is derived
/// (see <see cref="MatchBound"/>) from the decay settings and <see cref="StoredMinScore"/>.
/// </summary>
public sealed class MatchingOptions
{
    public const string SectionName = "Matching";

    /// <summary>How many candidates the SQL query returns at most (at least <see cref="MaxStored"/>, with slack for rows dropped at the rounding edge).</summary>
    public int TopK { get; set; } = 100;

    /// <summary>How many pairs of a listing are kept and written to its result document.</summary>
    public int MaxStored { get; set; } = 50;

    /// <summary>The distance step in kilometres: every step multiplies the score by <c>1 - DistanceLossPerStep</c>.</summary>
    public double DistanceStepKm { get; set; } = 15;

    /// <summary>The share of the score lost per distance step (0.08 = 8 %).</summary>
    public double DistanceLossPerStep { get; set; } = 0.08;

    /// <summary>The time step in days when the Found date is not before the Lost date.</summary>
    public double LateStepDays { get; set; } = 14;

    /// <summary>The share of the score lost per late step (0.07 = 7 %).</summary>
    public double LateLossPerStep { get; set; } = 0.07;

    /// <summary>The number of days in which the score halves when the Found date is before the Lost date.</summary>
    public double EarlyHalfLifeDays { get; set; } = 7;

    /// <summary>The lowest score that is stored (0.05 = 5 %).</summary>
    public double StoredMinScore { get; set; } = 0.05;

    /// <summary>
    /// A cosine similarity at or below this counts as 0 similarity. Calibrated on the K1 set for the shipped embedding text and model (FEAT-032);
    /// a new text or model needs a new calibration. Never below 0.30, so no score rises against the pre-FEAT-032 scale.
    /// </summary>
    public double SimilarityFloor { get; set; } = 0.75;

    /// <summary>A cosine similarity at or above this counts as full similarity (see <see cref="SimilarityFloor"/>). Never below 0.90.</summary>
    public double SimilarityCeiling { get; set; } = 0.95;

    /// <summary>The least confidence of a primary colour or a size that can raise a trait conflict (FEAT-032; weaker traits are never read).</summary>
    public double MinConflictConfidence { get; set; } = 0.8;

    /// <summary>The factor of the score when the primary colours clearly differ (0.5 halves it).</summary>
    public double ColourConflictFactor { get; set; } = 0.5;

    /// <summary>The factor of the score when one animal is small and the other large.</summary>
    public double SizeConflictFactor { get; set; } = 0.7;

    /// <summary>The least confidence of a colour (also an alternative) of the other side that shows the primary colours are compatible.</summary>
    public double ColourEvidenceMinConfidence { get; set; } = 0.5;

    /// <summary>The time one daily run may spend on the rescoring sweep (FEAT-032); the rest continues the next night.</summary>
    public TimeSpan RescoreBudget { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>How many counterpart documents one run rewrites at most; the rest heal at their next cycle.</summary>
    public int MaxCounterpartRewrites { get; set; } = 100;
}

/// <summary>Validates <see cref="MatchingOptions"/>. The messages name the configuration key only, never a value.</summary>
public sealed class MatchingOptionsValidator : IValidateOptions<MatchingOptions>
{
    /// <summary>The widest derived search radius a configuration may give (S-2): 2,000 km; the defaults give about 541 km.</summary>
    internal const double MaxRadiusMetres = 2_000_000;

    public ValidateOptionsResult Validate(string? name, MatchingOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var failures = new List<string>();
        Check(options.TopK is >= 1 and <= 200, "TopK", "an integer from 1 to 200", failures);
        Check(options.MaxStored is >= 1 and <= 100, "MaxStored", "an integer from 1 to 100", failures);
        Check(options.TopK >= options.MaxStored, "TopK", "at least MaxStored", failures);
        Check(options.DistanceStepKm is > 0 and <= 100, "DistanceStepKm", "above 0 and at most 100", failures);
        Check(options.DistanceLossPerStep is > 0 and <= 0.5, "DistanceLossPerStep", "above 0 and at most 0.5", failures);
        Check(options.LateStepDays is > 0 and <= 60, "LateStepDays", "above 0 and at most 60", failures);
        Check(options.LateLossPerStep is > 0 and <= 0.5, "LateLossPerStep", "above 0 and at most 0.5", failures);
        Check(options.EarlyHalfLifeDays is > 0 and <= 60, "EarlyHalfLifeDays", "above 0 and at most 60", failures);
        Check(options.StoredMinScore is >= 0.01 and <= 0.50, "StoredMinScore", "from 0.01 to 0.5", failures);
        Check(options.SimilarityFloor is >= 0.30 and < 1, "SimilarityFloor", "from 0.3 up to (not including) 1", failures);
        Check(options.SimilarityCeiling is >= 0.90 and <= 0.97, "SimilarityCeiling", "from 0.9 to 0.97", failures);
        Check(options.SimilarityFloor < options.SimilarityCeiling, "SimilarityFloor", "lower than SimilarityCeiling", failures);
        Check(options.MaxCounterpartRewrites is >= 1 and <= 1000, "MaxCounterpartRewrites", "an integer from 1 to 1000", failures);
        Check(options.MaxCounterpartRewrites >= options.MaxStored, "MaxCounterpartRewrites", "at least MaxStored", failures);
        Check(options.MinConflictConfidence is >= 0.5 and <= 1, "MinConflictConfidence", "from 0.5 to 1", failures);
        Check(options.ColourConflictFactor is > 0 and <= 1, "ColourConflictFactor", "above 0 and at most 1", failures);
        Check(options.SizeConflictFactor is > 0 and <= 1, "SizeConflictFactor", "above 0 and at most 1", failures);
        Check(options.ColourEvidenceMinConfidence >= 0 && options.ColourEvidenceMinConfidence <= options.MinConflictConfidence, "ColourEvidenceMinConfidence", "from 0 up to MinConflictConfidence", failures);
        Check(options.RescoreBudget >= TimeSpan.FromSeconds(30) && options.RescoreBudget <= TimeSpan.FromMinutes(8), "RescoreBudget", "from 00:00:30 to 00:08:00", failures);

        // The derived bound is built only from valid single values (no NaN or infinity from ln(0)); a bound that is too wide is reported under
        // the keys that cause it and is never narrowed silently.
        if (failures.Count == 0)
        {
            var (radiusMetres, daysAfter, daysBefore) = MatchBound.For(options);
            if (radiusMetres > MaxRadiusMetres)
            {
                failures.Add($"{MatchingOptions.SectionName}:DistanceLossPerStep, {MatchingOptions.SectionName}:DistanceStepKm and {MatchingOptions.SectionName}:StoredMinScore must give a search radius of at most {MaxRadiusMetres / 1000} km.");
            }

            if (daysAfter > MatchBound.MaxDays)
            {
                failures.Add($"{MatchingOptions.SectionName}:LateLossPerStep, {MatchingOptions.SectionName}:LateStepDays and {MatchingOptions.SectionName}:StoredMinScore must give a search bound of at most {MatchBound.MaxDays} days after the loss.");
            }

            if (daysBefore > MatchBound.MaxDays)
            {
                failures.Add($"{MatchingOptions.SectionName}:EarlyHalfLifeDays and {MatchingOptions.SectionName}:StoredMinScore must give a search bound of at most {MatchBound.MaxDays} days before the loss.");
            }
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }

    private static void Check(bool valid, string key, string rule, List<string> failures)
    {
        if (!valid)
        {
            failures.Add($"{MatchingOptions.SectionName}:{key} must be {rule}.");
        }
    }
}
