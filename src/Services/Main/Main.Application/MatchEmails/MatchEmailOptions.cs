using Microsoft.Extensions.Options;

namespace Main.Application.MatchEmails;

/// <summary>
/// How the match e-mails behave (FEAT-025, ADR-0037). Section <c>MatchEmails</c>. Contains no secret. Every key is optional; an invalid
/// one stops the start naming only the key.
/// </summary>
public sealed class MatchEmailOptions
{
    /// <summary>The configuration section name.</summary>
    public const string SectionName = "MatchEmails";

    /// <summary>The upper bound of <see cref="MaxMatchMailsQueuedPerHour"/>: Main's hourly send budget.</summary>
    public const int MaxHourlyLimit = 8;

    /// <summary>When <see langword="false"/> the planner plans nothing (mails already in the outbox still send).</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>The whole percentage (as the match card shows it) from which an AI pair is strong. 50 to 100.</summary>
    public int StrongScorePercent { get; set; } = 80;

    /// <summary>The most AI-match mails one recipient gets per UTC day. 1 to 10.</summary>
    public int AiDailyCapPerRecipient { get; set; } = 3;

    /// <summary>The most match mails (both kinds) queued in any rolling hour. 1 to <see cref="MaxHourlyLimit"/>.</summary>
    public int MaxMatchMailsQueuedPerHour { get; set; } = 4;

    /// <summary>A pending notice older than this many days is skipped as expired. 1 to 60.</summary>
    public int CarryMaxAgeDays { get; set; } = 14;

    /// <summary>How often the result documents are listed while Main is awake. 30 seconds to 10 minutes.</summary>
    public TimeSpan PollInterval { get; set; } = TimeSpan.FromMinutes(1);

    /// <summary>How far before the watermark the next listing starts (same-second writes, clock skew). 0 to 1 hour.</summary>
    public TimeSpan WatermarkOverlap { get; set; } = TimeSpan.FromMinutes(2);

    /// <summary>The most result documents read in one pass. 1 to 200.</summary>
    public int MaxDocumentsPerPass { get; set; } = 50;

    /// <summary>How many days back a chip match is looked for after a signal or a start. 1 to 30.</summary>
    public int ChipSweepWindowDays { get; set; } = 7;

    /// <summary>The most chip counterparts of one listing that are mailed. 1 to 20.</summary>
    public int MaxChipCounterpartsPerListing { get; set; } = 5;
}

/// <summary>Validates <see cref="MatchEmailOptions"/>. Messages name only the configuration key, never its value.</summary>
public sealed class MatchEmailOptionsValidator : IValidateOptions<MatchEmailOptions>
{
    public ValidateOptionsResult Validate(string? name, MatchEmailOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var failures = new List<string>();
        Range(options.StrongScorePercent, 50, 100, nameof(MatchEmailOptions.StrongScorePercent), failures);
        Range(options.AiDailyCapPerRecipient, 1, 10, nameof(MatchEmailOptions.AiDailyCapPerRecipient), failures);
        Range(options.MaxMatchMailsQueuedPerHour, 1, MatchEmailOptions.MaxHourlyLimit, nameof(MatchEmailOptions.MaxMatchMailsQueuedPerHour), failures);
        Range(options.CarryMaxAgeDays, 1, 60, nameof(MatchEmailOptions.CarryMaxAgeDays), failures);
        Range(options.MaxDocumentsPerPass, 1, 200, nameof(MatchEmailOptions.MaxDocumentsPerPass), failures);
        Range(options.ChipSweepWindowDays, 1, 30, nameof(MatchEmailOptions.ChipSweepWindowDays), failures);
        Range(options.MaxChipCounterpartsPerListing, 1, 20, nameof(MatchEmailOptions.MaxChipCounterpartsPerListing), failures);

        if (options.PollInterval < TimeSpan.FromSeconds(30) || options.PollInterval > TimeSpan.FromMinutes(10))
        {
            failures.Add($"{MatchEmailOptions.SectionName}:{nameof(MatchEmailOptions.PollInterval)} must be between 30 seconds and 10 minutes.");
        }

        if (options.WatermarkOverlap < TimeSpan.Zero || options.WatermarkOverlap > TimeSpan.FromHours(1))
        {
            failures.Add($"{MatchEmailOptions.SectionName}:{nameof(MatchEmailOptions.WatermarkOverlap)} must be between 0 and 1 hour.");
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }

    private static void Range(int value, int min, int max, string key, List<string> failures)
    {
        if (value < min || value > max)
        {
            failures.Add($"{MatchEmailOptions.SectionName}:{key} must be between {min} and {max}.");
        }
    }
}
