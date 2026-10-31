namespace Auth.Infrastructure.DeletionConfirmations;

/// <summary>
/// How the account-deletion confirmation e-mail behaves (<c>DeletionConfirmation</c> section, FEAT-012, ADR-0024). Contains no secret and
/// is never read from Key Vault. A missing key means the default; an invalid value stops the start naming only the key.
/// </summary>
public sealed class DeletionConfirmationOptions
{
    /// <summary>The configuration section name.</summary>
    public const string SectionName = "DeletionConfirmation";

    public const string EnabledKey = SectionName + ":Enabled";
    public const string SendWindowKey = SectionName + ":SendWindow";
    public const string MaxWaitForErasureKey = SectionName + ":MaxWaitForErasure";
    public const string BackoffKey = SectionName + ":Backoff";
    public const string LeaseDurationKey = SectionName + ":LeaseDuration";
    public const string WarnDueAfterKey = SectionName + ":WarnDueAfter";

    /// <summary>
    /// The longest a pass may run: the dispatcher cancels the pass after this time and leaves unsent rows to their leases. Auth sends at most
    /// two e-mails an hour, so this is generous; the lease must be longer so no other dispatcher takes a row that is still being sent.
    /// </summary>
    public static readonly TimeSpan MaxPassDuration = TimeSpan.FromMinutes(10);

    /// <summary>The most time the address may be kept after the erasure completed (story: 24 hours; also a database check constraint).</summary>
    public static readonly TimeSpan MaxSendWindow = TimeSpan.FromHours(24);

    /// <summary>The waits after a failed attempt when <see cref="Backoff"/> is not configured: 1 min, 5 min, 15 min, 1 h, 2 h, 4 h.</summary>
    public static readonly IReadOnlyList<TimeSpan> DefaultBackoff =
        [TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(15), TimeSpan.FromHours(1), TimeSpan.FromHours(2), TimeSpan.FromHours(4)];

    /// <summary>
    /// <see langword="false"/> stops <b>capturing</b> addresses at deletion time (no row is written at all); rows already stored are still sent
    /// or expire. Default <see langword="true"/>.
    /// </summary>
    public bool Enabled { get; set; } = true;

    /// <summary>How long after the erasure completed the mail may still be tried, then the address is deleted (at most 24 hours).</summary>
    public TimeSpan SendWindow { get; set; } = MaxSendWindow;

    /// <summary>How long after the deletion request the address is kept while Main has not confirmed the erasure (at most the 30-day erasure guarantee).</summary>
    public TimeSpan MaxWaitForErasure { get; set; } = TimeSpan.FromDays(30);

    /// <summary>Waits between attempts, one step per failed attempt; the last step repeats. 1 to 10 steps, ascending. Empty or missing means <see cref="DefaultBackoff"/>.</summary>
    public TimeSpan[]? Backoff { get; set; }

    /// <summary>How long a claimed row stays hidden from other dispatchers; must be longer than <see cref="MaxPassDuration"/>.</summary>
    public TimeSpan LeaseDuration { get; set; } = TimeSpan.FromMinutes(15);

    /// <summary>A due confirmation that waited longer than this makes the pass summary a warning.</summary>
    public TimeSpan WarnDueAfter { get; set; } = TimeSpan.FromHours(1);

    /// <summary>The steps in use.</summary>
    public IReadOnlyList<TimeSpan> BackoffSteps => Backoff is { Length: > 0 } configured ? configured : DefaultBackoff;

    /// <summary>The wait after the failed attempt number <paramref name="failedAttempts"/> (1 = the first failure); the last step repeats.</summary>
    public TimeSpan BackoffAfter(int failedAttempts)
    {
        var steps = BackoffSteps;
        return steps[Math.Clamp(failedAttempts - 1, 0, steps.Count - 1)];
    }
}
