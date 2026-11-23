using Microsoft.Extensions.Options;

namespace Main.Application.Listings.ChipMatching;

/// <summary>The settings of the exact microchip match (FEAT-017, ADR-0027), bound from the <c>ChipMatching</c> section. Contains no secret.</summary>
public sealed class ChipMatchingOptions
{
    public const string SectionName = "ChipMatching";

    /// <summary>A chip with fewer characters never matches (BR-1).</summary>
    public int MinKeyLength { get; set; } = 9;

    /// <summary>How many chip matches the redirect page and the matches list show before "and N more".</summary>
    public int RedirectTake { get; set; } = 5;

    /// <summary>How many counterparts one lost chip match refreshes; the rest refresh at their next change.</summary>
    public int FanOutCap { get; set; } = 20;
}

/// <summary>Validates <see cref="ChipMatchingOptions"/>. The messages name the configuration key only, never a value.</summary>
public sealed class ChipMatchingOptionsValidator : IValidateOptions<ChipMatchingOptions>
{
    public ValidateOptionsResult Validate(string? name, ChipMatchingOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var failures = new List<string>();
        Check(options.MinKeyLength is >= 9 and <= 23, "MinKeyLength", "an integer from 9 to 23", failures);
        Check(options.RedirectTake is >= 1 and <= 10, "RedirectTake", "an integer from 1 to 10", failures);
        Check(options.FanOutCap is >= 1 and <= 100, "FanOutCap", "an integer from 1 to 100", failures);

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }

    private static void Check(bool valid, string key, string rule, List<string> failures)
    {
        if (!valid)
        {
            failures.Add($"{ChipMatchingOptions.SectionName}:{key} must be {rule}.");
        }
    }
}
