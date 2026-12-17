namespace Auth.Infrastructure.UnverifiedRemoval;

/// <summary>The single row of <c>auth.UnverifiedRemovalState</c> as the run claim reads it.</summary>
/// <param name="LastRunAt">When the last claimed run started; <see langword="null"/> before the first run.</param>
/// <param name="NextRunAt">The earliest time of the next run; <see langword="null"/> means "may run now".</param>
internal sealed record RunState(DateTimeOffset? LastRunAt, DateTimeOffset? NextRunAt);

/// <summary>
/// The persistence port of the removal pass (FEAT-040, ADR-0043). The two run-claim methods and the three that change the run state or the moments
/// run inside the transaction of <c>ITransactionRunner</c>. Nothing here returns an address, a hash or a name: only ids, counts, times and flags.
/// <para>
/// <b>No method moves a moment earlier</b>: moments are set only where none exists, shifted only to a later time, cleared, or dropped with the
/// "kept" mark. The SQL is pinned by text and checked on LocalDB (9.2).
/// </para>
/// </summary>
internal interface IUnverifiedRemovalStore
{
    /// <summary>The clock of the database (UTC), to compare with the clock of this service.</summary>
    Task<DateTimeOffset> GetDatabaseTimeAsync(CancellationToken cancellationToken);

    /// <summary>Locks the single state row (<c>UPDLOCK</c>) and reads it; <see langword="null"/> when the row is missing.</summary>
    Task<RunState?> LockRunStateAsync(CancellationToken cancellationToken);

    /// <summary>Moves every stored moment that is earlier than <paramref name="floor"/> to <paramref name="floor"/>; later moments stay. Never moves one earlier.</summary>
    Task ShiftMomentsAsync(DateTimeOffset floor, CancellationToken cancellationToken);

    /// <summary>Clears the stored moment of every account that holds a role other than <c>User</c> (a new full period starts if the role is lost).</summary>
    Task ClearStaffMomentsAsync(CancellationToken cancellationToken);

    /// <summary>Writes both times of the run claim.</summary>
    Task SetRunAsync(DateTimeOffset lastRunAt, DateTimeOffset nextRunAt, CancellationToken cancellationToken);

    /// <summary>Writes only the time of the next run (Main did not answer: try again in an hour).</summary>
    Task SetNextRunAsync(DateTimeOffset nextRunAt, CancellationToken cancellationToken);

    /// <summary>At most <paramref name="take"/> candidates without a moment, oldest registration first.</summary>
    Task<IReadOnlyList<Guid>> ListWithoutMomentAsync(int take, CancellationToken cancellationToken);

    /// <summary>Sets the moment only while the account still has none and is not kept; <see langword="false"/> when nothing was changed.</summary>
    Task<bool> SetMomentAsync(Guid userId, DateTimeOffset moment, CancellationToken cancellationToken);

    /// <summary>Marks the account as kept for good and drops its moment.</summary>
    Task MarkKeptAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>The number of candidates whose moment is not later than <paramref name="now"/>.</summary>
    Task<int> CountDueAsync(DateTimeOffset now, CancellationToken cancellationToken);

    /// <summary>At most <paramref name="take"/> due candidates, oldest moment first.</summary>
    Task<IReadOnlyList<Guid>> ListDueAsync(DateTimeOffset now, int take, CancellationToken cancellationToken);

    /// <summary>Whether a verification link was issued to the account after <paramref name="since"/> (strictly later).</summary>
    Task<bool> HasFreshLinkAsync(Guid userId, DateTimeOffset since, CancellationToken cancellationToken);
}
