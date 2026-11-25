using Auth.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Auth.Infrastructure.DeletionConfirmations;

/// <summary>
/// EF Core implementation of <see cref="IDeletionConfirmationStore"/>. The SQL (filtered indexes, conditional updates, the lease) is verified by
/// the manual session; the shape of the queries is pinned without a database. A row is taken with a conditional update (<c>LockedUntil</c>
/// lease), so two dispatchers never get the same row. The address is read only by <see cref="ClaimDueAsync"/>.
/// </summary>
internal sealed class EfDeletionConfirmationStore(AuthDbContext db, IOptions<DeletionConfirmationOptions> options, IDeletionConfirmationBacklog backlog) : IDeletionConfirmationStore
{
    public async Task<int> RepairCompletedAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        var repaired = 0;
        foreach (var completed in await CompletedButNotDue().ToListAsync(cancellationToken))
        {
            repaired += await DeletionConfirmationCompletion.CompleteAsync(
                db, completed.UserId, completed.MainErasedAt, now, options.Value.SendWindow, cancellationToken);
        }

        // FEAT-018: a repaired row is a due confirmation that waits for the send budget, so the reserve applies from the start.
        if (repaired > 0)
        {
            backlog.SetWaitingForBudget(true);
        }

        return repaired;
    }

    public async Task<IReadOnlyList<ExpiredConfirmation>> DeleteExpiredAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        var expired = new List<ExpiredConfirmation>();
        foreach (var candidate in await Expired(now).ToListAsync(cancellationToken))
        {
            // The same condition again in the DELETE: a row that changed meanwhile (completed, then its stop moved) is not deleted by mistake.
            var deleted = await db.DeletionConfirmations
                .Where(row => row.UserId == candidate.UserId && row.DeleteBy <= now)
                .ExecuteDeleteAsync(cancellationToken);

            if (deleted == 1)
            {
                expired.Add(candidate);
            }
        }

        return expired;
    }

    public async Task<IReadOnlyList<DueConfirmation>> ClaimDueAsync(DateTimeOffset now, TimeSpan lease, int max, CancellationToken cancellationToken)
    {
        var candidates = await Due(now, max).ToListAsync(cancellationToken);
        var leaseUntil = now + lease;
        var claimed = new List<DueConfirmation>(candidates.Count);

        foreach (var candidate in candidates)
        {
            // The same conditions again, in the UPDATE: another dispatcher that took the row in between makes it 0 rows.
            var taken = await db.DeletionConfirmations
                .Where(row => row.UserId == candidate.UserId
                    && row.ErasureCompletedAt != null
                    && row.NextAttemptAt <= now
                    && row.DeleteBy > now
                    && (row.LockedUntil == null || row.LockedUntil <= now))
                .ExecuteUpdateAsync(setters => setters.SetProperty(row => row.LockedUntil, (DateTimeOffset?)leaseUntil), cancellationToken);

            if (taken == 1)
            {
                claimed.Add(new DueConfirmation
                {
                    UserId = candidate.UserId,
                    Email = candidate.Email,
                    MessageId = candidate.MessageId,
                    ErasureCompletedAt = candidate.ErasureCompletedAt,
                    Attempts = candidate.Attempts,
                    DeleteBy = candidate.DeleteBy,
                    LeaseUntil = leaseUntil,
                });
            }
        }

        return claimed;
    }

    public async Task<bool> CompleteAsync(Guid userId, DateTimeOffset leaseUntil, CancellationToken cancellationToken) =>
        await Held(userId, leaseUntil).ExecuteDeleteAsync(cancellationToken) == 1;

    public async Task<bool> PostponeAsync(Guid userId, DateTimeOffset leaseUntil, DateTimeOffset nextAttemptAt, CancellationToken cancellationToken) =>
        await Held(userId, leaseUntil).ExecuteUpdateAsync(
            setters => setters
                .SetProperty(row => row.NextAttemptAt, (DateTimeOffset?)nextAttemptAt)
                .SetProperty(row => row.LockedUntil, (DateTimeOffset?)null),
            cancellationToken) == 1;

    public async Task<bool> RecordFailureAsync(Guid userId, DateTimeOffset leaseUntil, DateTimeOffset nextAttemptAt, string code, CancellationToken cancellationToken)
    {
        var stored = Capped(code);
        return await Held(userId, leaseUntil).ExecuteUpdateAsync(
            setters => setters
                .SetProperty(row => row.Attempts, row => row.Attempts + 1)
                .SetProperty(row => row.NextAttemptAt, (DateTimeOffset?)nextAttemptAt)
                .SetProperty(row => row.LockedUntil, (DateTimeOffset?)null)
                .SetProperty(row => row.LastFailure, stored),
            cancellationToken) == 1;
    }

    public async Task<ConfirmationSummary> GetSummaryAsync(CancellationToken cancellationToken)
    {
        var row = await Summary().FirstOrDefaultAsync(cancellationToken);
        return row is null
            ? new ConfirmationSummary(0, 0, null, null, null)
            : new ConfirmationSummary(row.Due, row.Waiting, row.OldestCompletedAt, row.EarliestDue, row.EarliestStop);
    }

    /// <summary>The failure code as stored: only <c>[A-Za-z0-9._-]</c>, at most the column length (a provider code, never a message).</summary>
    internal static string Capped(string code)
    {
        // Anything outside [A-Za-z0-9._-] becomes "_" first, so no free text from a sender can be stored; then the column length.
        var clean = string.Create(code.Length, code, static (span, source) =>
        {
            for (var index = 0; index < span.Length; index++)
            {
                var c = source[index];
                span[index] = char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-' ? c : '_';
            }
        });
        return clean.Length <= DeletionConfirmation.MaxFailureLength ? clean : clean[..DeletionConfirmation.MaxFailureLength];
    }

    /// <summary>Confirmations that wait for the erasure although Main confirmed it: a join on the erasure row with <c>MainErasedAt IS NOT NULL</c>.</summary>
    internal IQueryable<CompletedErasure> CompletedButNotDue() =>
        db.DeletionConfirmations
            .AsNoTracking()
            .Where(row => row.ErasureCompletedAt == null)
            .Join(
                db.UserErasures.Where(erasure => erasure.MainErasedAt != null),
                row => row.UserId,
                erasure => erasure.UserId,
                (row, erasure) => new CompletedErasure(row.UserId, erasure.MainErasedAt!.Value));

    /// <summary>The rows past their hard stop (served by <c>IX_DeletionConfirmations_DeleteBy</c>). No address is selected.</summary>
    internal IQueryable<ExpiredConfirmation> Expired(DateTimeOffset now) =>
        db.DeletionConfirmations
            .AsNoTracking()
            .Where(row => row.DeleteBy <= now)
            .OrderBy(row => row.DeleteBy)
            .Select(row => new ExpiredConfirmation(row.UserId, row.Attempts, row.LastFailure, row.ErasureCompletedAt));

    /// <summary>
    /// The rows that may be taken now: erasure completed, due, before their hard stop, not leased by another dispatcher (the filtered index
    /// <c>IX_DeletionConfirmations_NextAttemptAt</c>). Oldest next attempt first, then by key so the order is stable.
    /// </summary>
    internal IQueryable<Candidate> Due(DateTimeOffset now, int max) =>
        db.DeletionConfirmations
            .AsNoTracking()
            .Where(row => row.ErasureCompletedAt != null
                && row.NextAttemptAt <= now
                && row.DeleteBy > now
                && (row.LockedUntil == null || row.LockedUntil <= now))
            .OrderBy(row => row.NextAttemptAt)
            .ThenBy(row => row.UserId)
            .Take(max)
            .Select(row => new Candidate(row.UserId, row.Email, row.MessageId, row.ErasureCompletedAt!.Value, row.Attempts, row.DeleteBy));

    /// <summary>The counts, the oldest completion, the earliest time a due row can be taken and the earliest hard stop.</summary>
    internal IQueryable<SummaryRow> Summary() =>
        db.DeletionConfirmations
            .AsNoTracking()
            .GroupBy(_ => 1)
            .Select(group => new SummaryRow(
                group.Count(row => row.ErasureCompletedAt != null),
                group.Count(row => row.ErasureCompletedAt == null),
                group.Min(row => row.ErasureCompletedAt),
                group.Min(row => row.ErasureCompletedAt != null
                    ? (DateTimeOffset?)(row.LockedUntil != null && row.LockedUntil > row.NextAttemptAt ? row.LockedUntil.Value : row.NextAttemptAt!.Value)
                    : null),
                group.Min(row => (DateTimeOffset?)row.DeleteBy)));

    /// <summary>The row, but only while <paramref name="leaseUntil"/> is still the lease on it.</summary>
    internal IQueryable<DeletionConfirmation> Held(Guid userId, DateTimeOffset leaseUntil) =>
        db.DeletionConfirmations.Where(row => row.UserId == userId && row.LockedUntil == leaseUntil);

    /// <summary>A candidate row with the address (needed to send). Not logged.</summary>
    internal sealed record Candidate(Guid UserId, string Email, Guid MessageId, DateTimeOffset ErasureCompletedAt, int Attempts, DateTimeOffset DeleteBy)
    {
        /// <summary>The type name only.</summary>
        public override string ToString() => nameof(Candidate);
    }

    /// <summary>The raw summary row.</summary>
    internal sealed record SummaryRow(int Due, int Waiting, DateTimeOffset? OldestCompletedAt, DateTimeOffset? EarliestDue, DateTimeOffset? EarliestStop);
}

/// <summary>A confirmation whose erasure was confirmed by Main at <paramref name="MainErasedAt"/>.</summary>
internal sealed record CompletedErasure(Guid UserId, DateTimeOffset MainErasedAt);
