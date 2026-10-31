namespace Auth.Infrastructure.DeletionConfirmations;

/// <summary>
/// A stored confirmation that was claimed for sending. Carries the address, so it is a class with a <see cref="ToString"/> that prints
/// nothing of it (a record would print every member). Never log it or any of its members except the ids.
/// </summary>
internal sealed class DueConfirmation
{
    /// <summary>The former user id.</summary>
    public required Guid UserId { get; init; }

    /// <summary>The address. Personal data.</summary>
    public required string Email { get; init; }

    /// <summary>The stable message id (provider operation id / Pickup file name).</summary>
    public required Guid MessageId { get; init; }

    /// <summary>When Main confirmed the erasure (shown in the mail).</summary>
    public required DateTimeOffset ErasureCompletedAt { get; init; }

    /// <summary>Failed attempts so far.</summary>
    public required int Attempts { get; init; }

    /// <summary>The hard stop of this row.</summary>
    public required DateTimeOffset DeleteBy { get; init; }

    /// <summary>The lease taken by the claim; every later write must still match it.</summary>
    public DateTimeOffset LeaseUntil { get; init; }

    /// <summary>The type name only.</summary>
    public override string ToString() => nameof(DueConfirmation);
}

/// <summary>A confirmation removed by the hard stop. No address.</summary>
/// <param name="UserId">The former user id.</param>
/// <param name="Attempts">Failed attempts so far.</param>
/// <param name="LastFailure">The provider code of the last failure, or <see langword="null"/>.</param>
/// <param name="ErasureCompletedAt">When Main confirmed the erasure; <see langword="null"/> when it never did.</param>
internal sealed record ExpiredConfirmation(Guid UserId, int Attempts, string? LastFailure, DateTimeOffset? ErasureCompletedAt);

/// <summary>What waits in the table. No address.</summary>
/// <param name="Due">Rows whose erasure completed (the mail is to be sent).</param>
/// <param name="Waiting">Rows still waiting for Main's confirmation.</param>
/// <param name="OldestCompletedAt">The earliest completion time of a due row.</param>
/// <param name="EarliestDue">The earliest time a due row can be taken (the later of its next attempt and the end of its lease).</param>
/// <param name="EarliestStop">The earliest hard stop of any row.</param>
internal sealed record ConfirmationSummary(int Due, int Waiting, DateTimeOffset? OldestCompletedAt, DateTimeOffset? EarliestDue, DateTimeOffset? EarliestStop);

/// <summary>
/// The rows of <c>auth.DeletionConfirmations</c> as the dispatcher uses them (FEAT-012, ADR-0024). Every write is one conditional statement,
/// so a repeat or a crash in the middle is harmless.
/// </summary>
internal interface IDeletionConfirmationStore
{
    /// <summary>
    /// Start-up repair: makes due every confirmation whose erasure is already confirmed (<c>UserErasures.MainErasedAt</c> set) but that was not
    /// made due, which would only happen if the two completion writes were ever split. The completion time shown in the mail stays the true one.
    /// Returns how many rows were repaired.
    /// </summary>
    Task<int> RepairCompletedAsync(DateTimeOffset now, CancellationToken cancellationToken);

    /// <summary>The hard stop: deletes every row with <c>DeleteBy &lt;= now</c> and returns what was deleted (no address). Runs before anything is sent.</summary>
    Task<IReadOnlyList<ExpiredConfirmation>> DeleteExpiredAsync(DateTimeOffset now, CancellationToken cancellationToken);

    /// <summary>Takes up to <paramref name="max"/> due, unleased rows with a lease of <paramref name="lease"/>; the oldest next attempt first.</summary>
    Task<IReadOnlyList<DueConfirmation>> ClaimDueAsync(DateTimeOffset now, TimeSpan lease, int max, CancellationToken cancellationToken);

    /// <summary>Deletes the row (sent, or rejected for good) while <paramref name="leaseUntil"/> is still the lease on it. <see langword="false"/>: the lease was lost.</summary>
    Task<bool> CompleteAsync(Guid userId, DateTimeOffset leaseUntil, CancellationToken cancellationToken);

    /// <summary>The provider asked to slow down: next attempt at <paramref name="nextAttemptAt"/>, no attempt counted, lease released.</summary>
    Task<bool> PostponeAsync(Guid userId, DateTimeOffset leaseUntil, DateTimeOffset nextAttemptAt, CancellationToken cancellationToken);

    /// <summary>A temporary failure: <c>Attempts + 1</c>, the next attempt, the provider code (never a message), lease released.</summary>
    Task<bool> RecordFailureAsync(Guid userId, DateTimeOffset leaseUntil, DateTimeOffset nextAttemptAt, string code, CancellationToken cancellationToken);

    /// <summary>The counts and the times the dispatcher sleeps by.</summary>
    Task<ConfirmationSummary> GetSummaryAsync(CancellationToken cancellationToken);
}
