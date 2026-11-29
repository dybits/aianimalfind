using System.Text.Json;
using AiAnalysis.Application.Matching;

namespace AiAnalysis.Evaluation;

/// <summary>A named set of matching settings that is evaluated.</summary>
internal sealed record Variant(string Name, MatchingOptions Options);

/// <summary>The variants of a run: the two built-ins and an optional custom one from a file.</summary>
internal static class Variants
{
    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web) { UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow };

    public const string SimilarityOnlyName = "similarity-only";
    public const string FullName = "full";

    /// <summary>
    /// The picture decides: the mildest valid losses (2 % per 15 km, 2 % per 14 days, a 60-day half life before the loss), so distance and time only
    /// break ties. The filters of the service still apply. (The multiplicative score has no "weight 0".)
    /// </summary>
    public static Variant SimilarityOnly() => new(
        SimilarityOnlyName,
        new MatchingOptions { DistanceLossPerStep = 0.02, LateLossPerStep = 0.02, EarlyHalfLifeDays = 60 });

    /// <summary>The formula of the service with its defaults.</summary>
    public static Variant Full() => new(FullName, new MatchingOptions());

    public static IReadOnlyList<Variant> BuiltIn() => [SimilarityOnly(), Full()];

    /// <summary>
    /// Reads a custom variant from JSON with the member names of <see cref="MatchingOptions"/> (camelCase), for example
    /// <c>{ "distanceLossPerStep": 0.05, "storedMinScore": 0.1 }</c>. Missing members keep the service defaults.
    /// </summary>
    /// <exception cref="LabelledSetException">The text is not valid JSON or the settings are not valid.</exception>
    public static Variant Parse(string name, string json)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        ArgumentNullException.ThrowIfNull(json);

        MatchingOptions? options;
        try
        {
            options = JsonSerializer.Deserialize<MatchingOptions>(json, _json);
        }
        catch (JsonException)
        {
            throw new LabelledSetException("The variant file is not valid (unknown member or not JSON).");
        }

        if (options is null)
        {
            throw new LabelledSetException("The variant file is empty.");
        }

        var validation = new MatchingOptionsValidator().Validate(null, options);
        if (validation.Failed)
        {
            throw new LabelledSetException("The variant settings are not valid: " + string.Join(" ", validation.Failures ?? []));
        }

        return new Variant(name, options);
    }
}
