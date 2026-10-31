namespace Auth.Infrastructure.Erasure;

/// <summary>A pending erasure as the delivery sees it.</summary>
/// <param name="UserId">The former user id.</param>
/// <param name="Attempts">How many calls to Main failed so far.</param>
/// <param name="RequestedAt">When the account was deleted.</param>
public sealed record PendingErasure(Guid UserId, int Attempts, DateTimeOffset RequestedAt);

/// <summary>How many erasures wait for Main and how old the oldest one is.</summary>
/// <param name="Count">Pending rows.</param>
/// <param name="Oldest">The earliest <c>RequestedAt</c> of a pending row (<see langword="null"/> when none).</param>
public sealed record PendingErasureSummary(int Count, DateTimeOffset? Oldest);

/// <summary>
/// The rows of <c>auth.UserErasures</c> as the delivery and its retrier use them. Reads that look for pending work touch only the
/// filtered index of pending rows. Every write is one conditional statement, so a repeat is harmless.
/// </summary>
public interface IPendingErasureStore
{
    /// <summary>The pending row of the user, or <see langword="null"/> when the row is missing or Main confirmed already.</summary>
    Task<PendingErasure?> GetPendingAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>Pending rows with <c>NextAttemptAt &lt;= now</c>, oldest request first, at most <paramref name="limit"/>.</summary>
    Task<IReadOnlyList<PendingErasure>> GetDueAsync(DateTimeOffset now, int limit, CancellationToken cancellationToken);

    /// <summary>
    /// Marks the row done: <c>MainErasedAt = now</c>, <c>NextAttemptAt = NULL</c> (keeps the check constraint true), and, in the same transaction,
    /// makes the stored deletion confirmation e-mail of this user due (FEAT-012). Both writes are conditional, so a repeat changes nothing.
    /// </summary>
    Task MarkDoneAsync(Guid userId, DateTimeOffset now, CancellationToken cancellationToken);

    /// <summary>Counts a failed attempt: <c>Attempts + 1</c>, the next attempt and the kind of failure. Only a pending row is changed.</summary>
    Task RecordFailureAsync(Guid userId, DeliveryFailureKind kind, DateTimeOffset nextAttemptAt, CancellationToken cancellationToken);

    /// <summary>The number of pending rows and the oldest request.</summary>
    Task<PendingErasureSummary> GetSummaryAsync(CancellationToken cancellationToken);

    /// <summary>The earliest <c>NextAttemptAt</c> of any pending row, or <see langword="null"/> when nothing is pending.</summary>
    Task<DateTimeOffset?> GetEarliestNextAttemptAsync(CancellationToken cancellationToken);
}
