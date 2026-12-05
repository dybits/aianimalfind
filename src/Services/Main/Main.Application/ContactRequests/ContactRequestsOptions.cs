using Microsoft.Extensions.Options;

namespace Main.Application.ContactRequests;

/// <summary>
/// The rules of contact requests that are configuration (FEAT-011, ADR-0022). Section <c>ContactRequests</c>; every key is optional and a
/// missing one means the default. No secret. An invalid value stops the start naming the key only.
/// </summary>
public sealed class ContactRequestsOptions
{
    /// <summary>The configuration section name.</summary>
    public const string SectionName = "ContactRequests";

    public const string LifetimeDaysKey = SectionName + ":LifetimeDays";
    public const string DailyLimitKey = SectionName + ":DailyLimit";
    public const string CooldownHoursKey = SectionName + ":CooldownHours";
    public const string MaxAttachmentsKey = SectionName + ":MaxAttachments";
    public const string ExpiryBatchDelayKey = SectionName + ":ExpiryBatchDelay";
    public const string ConsentVersionKey = SectionName + ":ConsentVersion";
    public const string MatchConsentVersionKey = SectionName + ":MatchConsentVersion";
    public const string RetentionDaysKey = SectionName + ":RetentionDays";

    /// <summary>How long the author has to answer (BR-5): 7 days.</summary>
    public int LifetimeDays { get; set; } = 7;

    /// <summary>The most requests one person may send in any rolling 24 hours, whatever happened to them (BR-2): 10. The Web text "Daily limit reached (10)" follows this value.</summary>
    public int DailyLimit { get; set; } = 10;

    /// <summary>How long after a request that was not accepted the same person may ask for the same listing again (A3): 24 hours.</summary>
    public int CooldownHours { get; set; } = 24;

    /// <summary>The most own listings a request may attach (BR-14): 3.</summary>
    public int MaxAttachments { get; set; } = 3;

    /// <summary>Expiry wake-ups closer than this are merged into one (PR 3), so a burst of requests wakes the serverless database once.</summary>
    public TimeSpan ExpiryBatchDelay { get; set; } = TimeSpan.FromMinutes(15);

    /// <summary>The version of the consent text the Web form shows; a request naming another version is refused.</summary>
    public int ConsentVersion { get; set; } = 1;

    /// <summary>The version of the match-confirmation consent text (origin <c>MatchConfirmation</c>, FEAT-029, ADR-0040) the Web form shows; a confirmation naming another version is refused. Bump together with the Web constant when the text changes.</summary>
    public int MatchConsentVersion { get; set; } = 1;

    /// <summary>How long finished requests that were not accepted are kept before the purge removes them (PR 3, Gate 2 Q3): 30 days.</summary>
    public int RetentionDays { get; set; } = 30;

    /// <summary>How long the author has to answer.</summary>
    public TimeSpan Lifetime => TimeSpan.FromDays(LifetimeDays);

    /// <summary>The wait after a request that was not accepted.</summary>
    public TimeSpan Cooldown => TimeSpan.FromHours(CooldownHours);

    /// <summary>The window the daily limit is counted over.</summary>
    public static readonly TimeSpan DailyWindow = TimeSpan.FromHours(24);
}

/// <summary>Validates <see cref="ContactRequestsOptions"/>. Messages name only the configuration key, never its value.</summary>
public sealed class ContactRequestsOptionsValidator : IValidateOptions<ContactRequestsOptions>
{
    public ValidateOptionsResult Validate(string? name, ContactRequestsOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var failures = new List<string>();

        if (options.LifetimeDays is < 1 or > 90)
        {
            failures.Add($"{ContactRequestsOptions.LifetimeDaysKey} must be between 1 and 90.");
        }

        if (options.DailyLimit is < 1 or > 100)
        {
            failures.Add($"{ContactRequestsOptions.DailyLimitKey} must be between 1 and 100.");
        }

        if (options.CooldownHours is < 0 or > 720)
        {
            failures.Add($"{ContactRequestsOptions.CooldownHoursKey} must be between 0 and 720.");
        }

        if (options.MaxAttachments is < 1 or > 3)
        {
            failures.Add($"{ContactRequestsOptions.MaxAttachmentsKey} must be between 1 and 3.");
        }

        if (options.ExpiryBatchDelay <= TimeSpan.Zero || options.ExpiryBatchDelay > TimeSpan.FromDays(1))
        {
            failures.Add($"{ContactRequestsOptions.ExpiryBatchDelayKey} must be greater than zero and at most one day.");
        }

        if (options.ConsentVersion is < 1 or > byte.MaxValue)
        {
            failures.Add($"{ContactRequestsOptions.ConsentVersionKey} must be between 1 and 255.");
        }

        if (options.MatchConsentVersion is < 1 or > byte.MaxValue)
        {
            failures.Add($"{ContactRequestsOptions.MatchConsentVersionKey} must be between 1 and 255.");
        }

        if (options.RetentionDays is < 1 or > 365)
        {
            failures.Add($"{ContactRequestsOptions.RetentionDaysKey} must be between 1 and 365.");
        }

        if (options.RetentionDays >= 1 && options.CooldownHours > options.RetentionDays * 24L)
        {
            failures.Add($"{ContactRequestsOptions.RetentionDaysKey} must keep finished requests at least as long as {ContactRequestsOptions.CooldownHoursKey}, or the purge would end the wait early.");
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }
}
