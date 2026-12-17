namespace Auth.Infrastructure.UnverifiedRemoval;

/// <summary>
/// The single row of <c>auth.UnverifiedRemovalState</c> (FEAT-040, ADR-0043). The worker locks it to claim a run, which makes "one run in
/// 20 hours" true with several replicas and many restarts. Holds two times and nothing about a person.
/// </summary>
internal sealed class UnverifiedRemovalState
{
    /// <summary>The only value of the key: the table holds exactly one row (check constraint).</summary>
    public const byte SingletonId = 1;

    /// <summary>The key, always <see cref="SingletonId"/>.</summary>
    public byte Id { get; set; } = SingletonId;

    /// <summary>When the last claimed run started; <see langword="null"/> before the first run.</summary>
    public DateTimeOffset? LastRunAt { get; set; }

    /// <summary>The earliest time of the next run; <see langword="null"/> means "may run now".</summary>
    public DateTimeOffset? NextRunAt { get; set; }
}
