using Main.Application.Email;
using Main.Domain.Email;
using Main.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Main.Infrastructure.Email;

/// <summary>
/// The e-mail outbox over EF Core (FEAT-011, ADR-0023): each call is one or two short statements outside any unit of work. A row is
/// taken with a conditional update (<c>LockedUntil</c> lease), so two dispatchers never get the same row; the state changes go through the
/// domain methods of <see cref="EmailOutboxItem"/>. Rows hold ids only.
/// </summary>
internal sealed class EfEmailOutboxStore(MainDbContext db) : IEmailOutboxStore
{
    public async Task<IReadOnlyList<DueEmail>> ClaimDueAsync(DateTimeOffset now, TimeSpan lease, int max, CancellationToken cancellationToken)
    {
        var candidates = await Due(now, max).ToListAsync(cancellationToken);
        var leaseUntil = now + lease;
        var claimed = new List<DueEmail>(candidates.Count);

        foreach (var candidate in candidates)
        {
            // The same conditions again, in the UPDATE: another dispatcher that took the row in between makes it 0 rows.
            var taken = await db.EmailOutbox
                .Where(item => item.Id == candidate.Id
                    && item.FailedAt == null
                    && item.NextAttemptAt <= now
                    && (item.LockedUntil == null || item.LockedUntil <= now))
                .ExecuteUpdateAsync(setters => setters.SetProperty(item => item.LockedUntil, leaseUntil), cancellationToken);

            if (taken == 1)
            {
                claimed.Add(candidate with { LeaseUntil = leaseUntil });
            }
        }

        return claimed;
    }

    public async Task<bool> CompleteAsync(long id, DateTimeOffset leaseUntil, CancellationToken cancellationToken) =>
        await Held(id, leaseUntil).ExecuteDeleteAsync(cancellationToken) == 1;

    public async Task<bool> PostponeAsync(long id, DateTimeOffset leaseUntil, DateTimeOffset nextAttemptAt, CancellationToken cancellationToken) =>
        await Held(id, leaseUntil).ExecuteUpdateAsync(
            setters => setters
                .SetProperty(item => item.NextAttemptAt, nextAttemptAt)
                .SetProperty(item => item.LockedUntil, (DateTimeOffset?)null),
            cancellationToken) == 1;

    public async Task<bool> RecordFailureAsync(long id, DateTimeOffset leaseUntil, DateTimeOffset nextAttemptAt, string code, CancellationToken cancellationToken)
    {
        var stored = EmailOutboxItem.Capped(code);
        return await Held(id, leaseUntil).ExecuteUpdateAsync(
            setters => setters
                .SetProperty(item => item.Attempts, item => item.Attempts + 1)
                .SetProperty(item => item.NextAttemptAt, nextAttemptAt)
                .SetProperty(item => item.LockedUntil, (DateTimeOffset?)null)
                .SetProperty(item => item.LastFailure, stored),
            cancellationToken) == 1;
    }

    public async Task<bool> MarkPermanentlyFailedAsync(long id, DateTimeOffset leaseUntil, DateTimeOffset now, string code, CancellationToken cancellationToken)
    {
        var stored = EmailOutboxItem.Capped(code);
        return await Held(id, leaseUntil).ExecuteUpdateAsync(
            setters => setters
                .SetProperty(item => item.Attempts, item => item.Attempts + 1)
                .SetProperty(item => item.FailedAt, (DateTimeOffset?)now)
                .SetProperty(item => item.LockedUntil, (DateTimeOffset?)null)
                .SetProperty(item => item.LastFailure, stored),
            cancellationToken) == 1;
    }

    public async Task<EmailOutboxSummary> GetSummaryAsync(CancellationToken cancellationToken)
    {
        var row = await Summary().FirstOrDefaultAsync(cancellationToken);
        return row is null ? new EmailOutboxSummary(0, null, null) : new EmailOutboxSummary(row.Pending, row.Oldest, row.EarliestWake);
    }

    /// <summary>
    /// The rows that may be taken now: still retried, due, not leased by another dispatcher. <c>ContactAccepted</c> first (it is what a
    /// person waits for), then the other contact kinds, then the match e-mails (chip before AI, FEAT-025), then the retention warning
    /// (FEAT-028, SEC-F28-08: a burst of warnings must not hold back match e-mails; a late warning only makes the deletion later), then the
    /// oldest, then by key so the order is stable.
    /// </summary>
    internal IQueryable<DueEmail> Due(DateTimeOffset now, int max) =>
        db.EmailOutbox
            .AsNoTracking()
            .Where(item => item.FailedAt == null
                && item.NextAttemptAt <= now
                && (item.LockedUntil == null || item.LockedUntil <= now))
            .OrderBy(item => item.Kind == EmailKind.ContactAccepted ? 0 : item.Kind == EmailKind.MatchChip ? 2 : item.Kind == EmailKind.MatchAi ? 3 : item.Kind == EmailKind.ListingRetentionWarning ? 4 : 1)
            .ThenBy(item => item.CreatedAt)
            .ThenBy(item => item.Id)
            .Take(max)
            .Select(item => new DueEmail(
                item.Id,
                item.MessageId,
                item.Kind,
                item.RecipientUserId,
                item.CounterpartUserId,
                item.ContactRequestId,
                item.Attempts,
                item.CreatedAt,
                default,
                item.MatchNoticeId));

    /// <summary>The count, the oldest queued row and the earliest time a pending row can be taken (the later of its next attempt and the end of its lease).</summary>
    internal IQueryable<SummaryRow> Summary() =>
        db.EmailOutbox
            .AsNoTracking()
            .Where(item => item.FailedAt == null)
            .GroupBy(_ => 1)
            .Select(group => new SummaryRow(
                group.Count(),
                group.Min(item => (DateTimeOffset?)item.CreatedAt),
                group.Min(item => (DateTimeOffset?)(item.LockedUntil != null && item.LockedUntil > item.NextAttemptAt ? item.LockedUntil.Value : item.NextAttemptAt))));

    /// <summary>The row, but only while it is not failed for good and <paramref name="leaseUntil"/> is still the lease on it.</summary>
    internal IQueryable<EmailOutboxItem> Held(long id, DateTimeOffset leaseUntil) =>
        db.EmailOutbox.Where(item => item.Id == id && item.FailedAt == null && item.LockedUntil == leaseUntil);

    /// <summary>The raw summary row.</summary>
    internal sealed record SummaryRow(int Pending, DateTimeOffset? Oldest, DateTimeOffset? EarliestWake);
}
