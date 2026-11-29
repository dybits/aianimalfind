using Microsoft.Extensions.Options;

namespace Main.Application.Listings.Matches;

/// <summary>
/// How the AI suggestions are shown (FEAT-022, ADR-0034), bound from the <c>MatchDisplay</c> section. A display rule of Main, not of the score: the
/// AI service stores every pair from its own minimum, Main only decides which are shown at first and which on request. Contains no secret.
/// </summary>
public sealed class MatchDisplayOptions
{
    public const string SectionName = "MatchDisplay";

    /// <summary>The borders used when none are configured: 30 %, 20 %, 10 % and 5 %.</summary>
    public static IReadOnlyList<int> DefaultBorders { get; } = [30, 20, 10, 5];

    /// <summary>
    /// The tier borders in whole percent, strictly descending. Tier 0 holds scores from the first border up, tier 1 from the second up to the first,
    /// and so on; the last border is also the floor under which nothing is shown. Bound as a nullable array on purpose: configuration binding
    /// appends to a non-empty default array instead of replacing it, so the default lives in <see cref="Borders"/>.
    /// </summary>
    public int[]? TierBordersPercent { get; set; }

    /// <summary>How many vector suggestions one response carries at most.</summary>
    public int MaxItems { get; set; } = 50;

    /// <summary>The borders in effect: the configured ones, or <see cref="DefaultBorders"/> when none are configured.</summary>
    public IReadOnlyList<int> Borders => TierBordersPercent ?? DefaultBorders;
}

/// <summary>Validates <see cref="MatchDisplayOptions"/>. The messages name the configuration key only, never a value.</summary>
public sealed class MatchDisplayOptionsValidator : IValidateOptions<MatchDisplayOptions>
{
    public ValidateOptionsResult Validate(string? name, MatchDisplayOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var failures = new List<string>();
        var borders = options.Borders;
        var valid = borders.Count is >= 2 and <= 6
            && borders.All(border => border is >= 1 and <= 100)
            && borders.Zip(borders.Skip(1), (higher, lower) => higher > lower).All(descending => descending);
        Check(valid, "TierBordersPercent", "2 to 6 whole percentages from 1 to 100, strictly descending", failures);
        Check(options.MaxItems is >= 1 and <= 100, "MaxItems", "an integer from 1 to 100", failures);

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }

    private static void Check(bool valid, string key, string rule, List<string> failures)
    {
        if (!valid)
        {
            failures.Add($"{MatchDisplayOptions.SectionName}:{key} must be {rule}.");
        }
    }
}
