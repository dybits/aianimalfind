namespace Auth.Infrastructure.UnverifiedRemoval;

/// <summary>
/// The automatic removal of password accounts whose e-mail address is never verified (<c>UnverifiedRemoval</c> section, FEAT-040,
/// ADR-0043). Contains no secret. Changing <see cref="Period"/> touches only accounts registered afterwards: every stored moment stays.
/// A missing section means <see cref="UnverifiedRemovalMode.Off"/>: when in doubt, nobody is removed.
/// </summary>
public sealed class UnverifiedRemovalOptions
{
    public const string SectionName = "UnverifiedRemoval";
    public const string ModeKey = SectionName + ":Mode";
    public const string PeriodKey = SectionName + ":Period";
    public const string MaxPerRunKey = SectionName + ":MaxPerRun";
    public const string StopAboveKey = SectionName + ":StopAbove";

    /// <summary>The shortest allowed period.</summary>
    public static readonly TimeSpan MinPeriod = TimeSpan.FromDays(3);

    /// <summary>The longest allowed period.</summary>
    public static readonly TimeSpan MaxPeriod = TimeSpan.FromDays(30);

    /// <summary>The off switch. Default <see cref="UnverifiedRemovalMode.Off"/>; the shipped <c>appsettings.json</c> says <c>Remove</c>.</summary>
    public UnverifiedRemovalMode Mode { get; set; } = UnverifiedRemovalMode.Off;

    /// <summary>How long after registering an unverified account is kept: whole days, 3 to 30 (default 7).</summary>
    public TimeSpan Period { get; set; } = TimeSpan.FromDays(7);

    /// <summary>The most accounts one run removes (1 to 50, default 10).</summary>
    public int MaxPerRun { get; set; } = 10;

    /// <summary>When more accounts than this are due, the run removes nobody and logs an error (1 to 500, not below <see cref="MaxPerRun"/>, default 20).</summary>
    public int StopAbove { get; set; } = 20;
}
