using Microsoft.Extensions.Options;

namespace Main.Application.Listings.Retention;

/// <summary>
/// How the listing purge and retention worker behaves (<c>Retention</c> section, FEAT-028, ADR-0039). Contains no secret. Every key is optional and a missing one means the
/// default; an invalid value stops the start naming only the key. The business promises (six calendar months, the seven-day warning, the seven-day restore floor) are domain
/// constants in <see cref="Main.Domain.Listings.ListingRetention"/>, not options.
/// </summary>
public sealed class RetentionOptions
{
    /// <summary>The configuration section name.</summary>
    public const string SectionName = "Retention";

    public const string EnabledKey = SectionName + ":Enabled";
    public const string StartDelayKey = SectionName + ":StartDelay";
    public const string PassIntervalKey = SectionName + ":PassInterval";
    public const string MaxPurgesPerPassKey = SectionName + ":MaxPurgesPerPass";
    public const string MaxPassDurationKey = SectionName + ":MaxPassDuration";
    public const string MaxWarningsQueuedPerPassKey = SectionName + ":MaxWarningsQueuedPerPass";
    public const string LegacyFloorKey = SectionName + ":LegacyFloor";
    public const string CreationLedgerKeepKey = SectionName + ":CreationLedgerKeep";

    /// <summary>When <see langword="false"/> the worker does nothing at all (an emergency switch; the default is on).</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>The wait after start-up before the first pass, so the host is not held up.</summary>
    public TimeSpan StartDelay { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>The wait between two passes while Main is awake.</summary>
    public TimeSpan PassInterval { get; set; } = TimeSpan.FromHours(1);

    /// <summary>The most listings one pass purges; the rest wait for the next pass or signal.</summary>
    public int MaxPurgesPerPass { get; set; } = 200;

    /// <summary>The most authors one pass queues a warning e-mail for (one e-mail per author); the rest wait for the next pass.</summary>
    public int MaxWarningsQueuedPerPass { get; set; } = 200;

    /// <summary>The earliest a legacy Closed listing without a date (closed before the retention feature existed) can be deleted: this long after the date was first set (FEAT-028, US-5).</summary>
    public TimeSpan LegacyFloor { get; set; } = TimeSpan.FromDays(30);

    /// <summary>The longest one pass runs; it stops before the next listing once this is over.</summary>
    public TimeSpan MaxPassDuration { get; set; } = TimeSpan.FromMinutes(4);

    /// <summary>How long a creation-ledger row is kept (the daily cap looks back 24 hours, so 48 hours leaves a safe margin).</summary>
    public TimeSpan CreationLedgerKeep { get; set; } = TimeSpan.FromHours(48);
}

/// <summary>Validates <see cref="RetentionOptions"/>. Messages name only the configuration key, never its value.</summary>
public sealed class RetentionOptionsValidator : IValidateOptions<RetentionOptions>
{
    public ValidateOptionsResult Validate(string? name, RetentionOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var failures = new List<string>();

        if (options.StartDelay < TimeSpan.Zero || options.StartDelay > TimeSpan.FromHours(1))
        {
            failures.Add($"{RetentionOptions.StartDelayKey} must be between 0 and 1 hour.");
        }

        if (options.PassInterval < TimeSpan.FromMinutes(1) || options.PassInterval > TimeSpan.FromDays(1))
        {
            failures.Add($"{RetentionOptions.PassIntervalKey} must be between 1 minute and 1 day.");
        }

        if (options.MaxPurgesPerPass is < 1 or > 10_000)
        {
            failures.Add($"{RetentionOptions.MaxPurgesPerPassKey} must be between 1 and 10000.");
        }

        if (options.MaxWarningsQueuedPerPass is < 1 or > 10_000)
        {
            failures.Add($"{RetentionOptions.MaxWarningsQueuedPerPassKey} must be between 1 and 10000.");
        }

        if (options.LegacyFloor < TimeSpan.FromDays(8) || options.LegacyFloor > TimeSpan.FromDays(365))
        {
            failures.Add($"{RetentionOptions.LegacyFloorKey} must be between 8 and 365 days.");
        }

        if (options.MaxPassDuration < TimeSpan.FromSeconds(10) || options.MaxPassDuration > TimeSpan.FromMinutes(30))
        {
            failures.Add($"{RetentionOptions.MaxPassDurationKey} must be between 10 seconds and 30 minutes.");
        }

        if (options.CreationLedgerKeep < TimeSpan.FromHours(25) || options.CreationLedgerKeep > TimeSpan.FromDays(30))
        {
            failures.Add($"{RetentionOptions.CreationLedgerKeepKey} must be between 25 hours and 30 days.");
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }
}
