using Microsoft.Extensions.Options;

namespace AiAnalysis.Application;

/// <summary>The usage caps and switches of the AI service (<c>Ai</c> section). No secret.</summary>
public sealed class AiOptions
{
    public const string SectionName = "Ai";

    /// <summary>The kill switch: <see langword="false"/> means no model call is made and photos stay pending. Takes effect on restart.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>The most model calls per UTC day (US-7).</summary>
    public int DailyClaudeCallCap { get; set; } = 200;

    /// <summary>The most model calls per author in any 24 hours (US-7).</summary>
    public int PerUserCallsPer24Hours { get; set; } = 25;

    /// <summary>The most analysis cycles per listing per UTC day.</summary>
    public int MaxCyclesPerListingPerDay { get; set; } = 10;

    /// <summary>The most model calls in one cycle (one per photo, at most five photos).</summary>
    public int MaxCallsPerCycle { get; set; } = 5;

    /// <summary>A photo larger than this is replaced by its thumbnail (the API limit is 5 MB).</summary>
    public int MaxImageBytes { get; set; } = 4_500_000;

    /// <summary>How long a lease lasts; renewed after every step.</summary>
    public TimeSpan LeaseDuration { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>
    /// The longest the daily run spends on account-erasure tombstones before it goes on with the routine maintenance (default 4 minutes, well under the
    /// 10-minute function timeout). Tombstones not reached stay and are looked at by the next run.
    /// </summary>
    public TimeSpan ErasureSweepBudget { get; set; } = TimeSpan.FromMinutes(4);
}

/// <summary>Validates <see cref="AiOptions"/> at start-up. Messages name only the configuration key.</summary>
public sealed class AiOptionsValidator : IValidateOptions<AiOptions>
{
    public ValidateOptionsResult Validate(string? name, AiOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var failures = new List<string>();
        Require(options.DailyClaudeCallCap is >= 1 and <= 100_000, "Ai:DailyClaudeCallCap must be between 1 and 100000.", failures);
        Require(options.PerUserCallsPer24Hours is >= 1 and <= 10_000, "Ai:PerUserCallsPer24Hours must be between 1 and 10000.", failures);
        Require(options.MaxCyclesPerListingPerDay is >= 1 and <= 200, "Ai:MaxCyclesPerListingPerDay must be between 1 and 200.", failures);
        Require(options.MaxCallsPerCycle is >= 1 and <= 5, "Ai:MaxCallsPerCycle must be between 1 and 5.", failures);
        Require(options.MaxImageBytes is >= 100_000 and <= 5_000_000, "Ai:MaxImageBytes must be between 100000 and 5000000.", failures);
        Require(options.ErasureSweepBudget >= TimeSpan.FromSeconds(10) && options.ErasureSweepBudget <= TimeSpan.FromMinutes(8), "Ai:ErasureSweepBudget must be between 10 seconds and 8 minutes.", failures);
        Require(options.LeaseDuration >= TimeSpan.FromSeconds(30) && options.LeaseDuration <= TimeSpan.FromMinutes(30), "Ai:LeaseDuration must be between 30 seconds and 30 minutes.", failures);

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }

    private static void Require(bool condition, string message, List<string> failures)
    {
        if (!condition)
        {
            failures.Add(message);
        }
    }
}

/// <summary>
/// The Anthropic API key (<c>Anthropic</c> section). <see cref="ApiKey"/> is a secret from Key Vault (secret <c>Anthropic--ApiKey</c>): never log it.
/// The vault holds the sentinel <see cref="UnsetSentinel"/> (or nothing) until the human sets the real key.
/// </summary>
public sealed class AnthropicKeyOptions
{
    public const string SectionName = "Anthropic";
    public const string ApiKeyKey = SectionName + ":ApiKey";

    /// <summary>The placeholder the secret holds until a real key is set.</summary>
    public const string UnsetSentinel = "UNSET";

    /// <summary>Secret - Key Vault. Never log it.</summary>
    public string? ApiKey { get; set; }

    /// <summary>True when the key is empty, whitespace or the placeholder.</summary>
    public bool IsMissing => string.IsNullOrWhiteSpace(ApiKey) || string.Equals(ApiKey.Trim(), UnsetSentinel, StringComparison.OrdinalIgnoreCase);
}
