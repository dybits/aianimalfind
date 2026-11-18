using Microsoft.Extensions.Options;

namespace AiAnalysis.Application.Matching;

/// <summary>The weights of the three score components. Each is 0 to 1 and together they are 1 (a tolerance of 0.001).</summary>
public sealed class MatchWeights
{
    public double Similarity { get; set; } = 0.70;

    public double Geo { get; set; } = 0.20;

    public double Time { get; set; } = 0.10;
}

/// <summary>
/// The settings of the vector matching (FEAT-017, ADR-0018 as amended), bound from the <c>Matching</c> section. Contains no secret. Changing a
/// value changes only what is stored from the next run of a listing on; the stored pairs are derived data.
/// </summary>
public sealed class MatchingOptions
{
    public const string SectionName = "Matching";

    /// <summary>How many candidates the SQL query returns at most.</summary>
    public int TopK { get; set; } = 50;

    /// <summary>How many pairs of a listing are kept and written to its result document.</summary>
    public int MaxStored { get; set; } = 20;

    /// <summary>The radius around the public point, in metres.</summary>
    public double RadiusMetres { get; set; } = 100_000;

    /// <summary>For a Lost listing: how many days before the loss date a Found listing may be dated.</summary>
    public int WindowBeforeLostDays { get; set; } = 14;

    /// <summary>For a Lost listing: how many days after the loss date a Found listing may be dated.</summary>
    public int WindowAfterLostDays { get; set; } = 60;

    public MatchWeights Weights { get; set; } = new();

    /// <summary>The lowest score that is stored.</summary>
    public double MinScore { get; set; } = 0.50;

    /// <summary>A cosine similarity at or below this counts as 0 similarity.</summary>
    public double SimilarityFloor { get; set; } = 0.30;

    /// <summary>A cosine similarity at or above this counts as full similarity.</summary>
    public double SimilarityCeiling { get; set; } = 0.90;

    public double GeoDecayKm { get; set; } = 10;

    /// <summary>Decay of the time component when the Found date is not before the Lost date.</summary>
    public double LateFoundDecayDays { get; set; } = 21;

    /// <summary>Decay of the time component when the Found date is before the Lost date.</summary>
    public double EarlyFoundDecayDays { get; set; } = 3;

    /// <summary>How many counterpart documents one run rewrites at most; the rest heal at their next cycle.</summary>
    public int MaxCounterpartRewrites { get; set; } = 100;
}

/// <summary>Validates <see cref="MatchingOptions"/>. The messages name the configuration key only, never a value.</summary>
public sealed class MatchingOptionsValidator : IValidateOptions<MatchingOptions>
{
    public ValidateOptionsResult Validate(string? name, MatchingOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var failures = new List<string>();
        Check(options.TopK is >= 1 and <= 100, "TopK", "an integer from 1 to 100", failures);
        Check(options.MaxStored is >= 1 and <= 50, "MaxStored", "an integer from 1 to 50", failures);
        Check(options.RadiusMetres is >= 1_000 and <= 200_000, "RadiusMetres", "from 1000 to 200000", failures);
        Check(options.WindowBeforeLostDays is >= 0 and <= 365, "WindowBeforeLostDays", "an integer from 0 to 365", failures);
        Check(options.WindowAfterLostDays is >= 0 and <= 365, "WindowAfterLostDays", "an integer from 0 to 365", failures);

        var weights = options.Weights ?? new MatchWeights();
        Check(weights.Similarity is >= 0 and <= 1, "Weights:Similarity", "from 0 to 1", failures);
        Check(weights.Geo is >= 0 and <= 1, "Weights:Geo", "from 0 to 1", failures);
        Check(weights.Time is >= 0 and <= 1, "Weights:Time", "from 0 to 1", failures);
        Check(Math.Abs(weights.Similarity + weights.Geo + weights.Time - 1) <= 0.001, "Weights", "three values that add up to 1", failures);

        Check(options.MinScore is >= 0 and <= 1, "MinScore", "from 0 to 1", failures);
        Check(options.SimilarityFloor is >= 0 and < 1, "SimilarityFloor", "from 0 up to (not including) 1", failures);
        Check(options.SimilarityCeiling is > 0 and <= 1, "SimilarityCeiling", "above 0 and at most 1", failures);
        Check(options.SimilarityFloor < options.SimilarityCeiling, "SimilarityFloor", "lower than SimilarityCeiling", failures);
        Check(options.GeoDecayKm is > 0 and <= 1000, "GeoDecayKm", "above 0 and at most 1000", failures);
        Check(options.LateFoundDecayDays is > 0 and <= 365, "LateFoundDecayDays", "above 0 and at most 365", failures);
        Check(options.EarlyFoundDecayDays is > 0 and <= 365, "EarlyFoundDecayDays", "above 0 and at most 365", failures);
        Check(options.MaxCounterpartRewrites is >= 1 and <= 1000, "MaxCounterpartRewrites", "an integer from 1 to 1000", failures);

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
