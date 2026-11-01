namespace Auth.Infrastructure.EmailVerification;

/// <summary>
/// How e-mail verification behaves (<c>EmailVerification</c> section, FEAT-013, ADR-0025). Contains no secret and is never read from Key
/// Vault. A missing key means the default; an invalid value stops the start naming only the key. The public web origin used in the link is
/// <c>Email:WebBaseUrl</c> (validated by the e-mail block).
/// </summary>
public sealed class EmailVerificationOptions
{
    /// <summary>The configuration section name.</summary>
    public const string SectionName = "EmailVerification";

    public const string LinkLifetimeKey = SectionName + ":LinkLifetime";
    public const string CooldownKey = SectionName + ":Cooldown";
    public const string MaxPerHourKey = SectionName + ":MaxPerHour";
    public const string MaxPerDayKey = SectionName + ":MaxPerDay";
    public const string SendTimeoutKey = SectionName + ":SendTimeout";
    public const string TokenRetentionKey = SectionName + ":TokenRetention";

    /// <summary>How long a link works (story: 24 hours).</summary>
    public TimeSpan LinkLifetime { get; set; } = TimeSpan.FromHours(24);

    /// <summary>The wait between two links of one account (story: 60 seconds). Registration is exempt.</summary>
    public TimeSpan Cooldown { get; set; } = TimeSpan.FromSeconds(60);

    /// <summary>How many links one account may get in a rolling hour, the registration link included (story: 3; lowered to 2 by SEC-013-01 so it never exceeds Auth's process budget <c>Email:MaxPerHour</c>).</summary>
    public int MaxPerHour { get; set; } = 2;

    /// <summary>
    /// How many links one account may get in a rolling 24 hours, the registration link included (SEC-013-01: one account must not drain the shared
    /// send budget for days). Counted from token rows, so <see cref="TokenRetention"/> must be at least 24 hours.
    /// </summary>
    public int MaxPerDay { get; set; } = 5;

    /// <summary>The longest the request waits for the mail provider (ADR-0025: 5 seconds).</summary>
    public TimeSpan SendTimeout { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>How long old token rows are kept before the next issue trims them; older links show the generic "not valid" page (30 days).</summary>
    public TimeSpan TokenRetention { get; set; } = TimeSpan.FromDays(30);
}
