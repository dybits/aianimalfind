using Auth.Infrastructure.DeletionConfirmations;
using Auth.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Auth.Infrastructure.Erasure;

/// <summary>
/// EF Core implementation of <see cref="IPendingErasureStore"/>. The SQL is verified by the manual session; the shape of the queries
/// (pending filter that matches the filtered index) is pinned without a database.
/// </summary>
internal sealed class EfPendingErasureStore(
    AuthDbContext db,
    ITransactionRunner transactions,
    IOptions<DeletionConfirmationOptions> confirmation) : IPendingErasureStore
{
    public Task<PendingErasure?> GetPendingAsync(Guid userId, CancellationToken cancellationToken) =>
        Pending()
            .Where(erasure => erasure.UserId == userId)
            .Select(erasure => new PendingErasure(erasure.UserId, erasure.Attempts, erasure.RequestedAt))
            .FirstOrDefaultAsync(cancellationToken);

    public async Task<IReadOnlyList<PendingErasure>> GetDueAsync(DateTimeOffset now, int limit, CancellationToken cancellationToken) =>
        await DueQuery(now, limit).ToListAsync(cancellationToken);

    public Task MarkDoneAsync(Guid userId, DateTimeOffset now, CancellationToken cancellationToken) =>
        // Both statements in one transaction (FEAT-012): "Main confirmed" and "the confirmation e-mail is due" are never one without the other.
        // Each is conditional, so a repeat after a lost answer, or a retry of the whole transaction, changes nothing.
        transactions.RunAsync(
            async operationToken =>
            {
                await Pending()
                    .Where(erasure => erasure.UserId == userId)
                    .ExecuteUpdateAsync(
                        setters => setters
                            .SetProperty(erasure => erasure.MainErasedAt, now)
                            .SetProperty(erasure => erasure.NextAttemptAt, (DateTimeOffset?)null),
                        operationToken);

                await DeletionConfirmationCompletion.CompleteAsync(db, userId, now, now, confirmation.Value.SendWindow, operationToken);
                return true;
            },
            cancellationToken);

    public Task RecordFailureAsync(Guid userId, DeliveryFailureKind kind, DateTimeOffset nextAttemptAt, CancellationToken cancellationToken) =>
        Pending()
            .Where(erasure => erasure.UserId == userId)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(erasure => erasure.Attempts, erasure => erasure.Attempts + 1)
                    .SetProperty(erasure => erasure.NextAttemptAt, nextAttemptAt)
                    .SetProperty(erasure => erasure.LastFailure, (DeliveryFailureKind?)kind),
                cancellationToken);

    public async Task<PendingErasureSummary> GetSummaryAsync(CancellationToken cancellationToken)
    {
        var summary = await Pending()
            .GroupBy(_ => 1)
            .Select(group => new { Count = group.Count(), Oldest = group.Min(erasure => erasure.RequestedAt) })
            .FirstOrDefaultAsync(cancellationToken);

        return summary is null ? new PendingErasureSummary(0, null) : new PendingErasureSummary(summary.Count, summary.Oldest);
    }

    public Task<DateTimeOffset?> GetEarliestNextAttemptAsync(CancellationToken cancellationToken) =>
        Pending().MinAsync(erasure => erasure.NextAttemptAt, cancellationToken);

    /// <summary>Pending rows: exactly the filter of the filtered index <c>IX_UserErasures_Pending</c>.</summary>
    internal IQueryable<UserErasure> Pending() => db.UserErasures.Where(erasure => erasure.MainErasedAt == null);

    /// <summary>The due rows, oldest request first.</summary>
    internal IQueryable<PendingErasure> DueQuery(DateTimeOffset now, int limit) =>
        Pending()
            .AsNoTracking()
            .Where(erasure => erasure.NextAttemptAt <= now)
            .OrderBy(erasure => erasure.RequestedAt)
            .Select(erasure => new PendingErasure(erasure.UserId, erasure.Attempts, erasure.RequestedAt))
            .Take(limit);
}
