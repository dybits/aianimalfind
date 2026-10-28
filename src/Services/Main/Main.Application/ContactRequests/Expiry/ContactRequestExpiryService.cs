using Main.Application.Abstractions;
using Main.Application.Email;
using Main.Application.Observability;
using Main.Domain.Email;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Main.Application.ContactRequests.Expiry;

/// <summary>An Open request whose expiry time has come: the id and who must be told it was not accepted.</summary>
public sealed record DueRequest(Guid Id, Guid RequesterId);

/// <summary>
/// The reads and deletes of the expiry worker (ids and times only; each call one short statement outside a unit of work). Storing an
/// expiry is not here: it is <see cref="IContactRequestRepository.TryExpireAsync"/>, the same conditional statement the answer uses.
/// </summary>
public interface IContactRequestExpiryStore
{
    /// <summary>Up to <paramref name="max"/> requests stored as Open whose expiry time is at or before <paramref name="now"/>, oldest expiry first.</summary>
    Task<IReadOnlyList<DueRequest>> GetDueAsync(DateTimeOffset now, int max, CancellationToken cancellationToken);

    /// <summary>The earliest expiry time of the requests stored as Open, or <see langword="null"/> when none is open.</summary>
    Task<DateTimeOffset?> GetEarliestOpenExpiryAsync(CancellationToken cancellationToken);

    /// <summary>
    /// The oldest time at which something the purge removes came into being: the earliest <c>ClosedAt</c> of a Declined / Expired / Cancelled
    /// request or the earliest <c>FailedAt</c> of a failed e-mail row that is not a ContactAccepted one; <see langword="null"/> when there is none.
    /// The pass uses it to wake up when that row passes retention, so the purge also happens on an otherwise idle system.
    /// </summary>
    Task<DateTimeOffset?> GetOldestPurgeableAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Deletes the finished requests that were not accepted (Declined, Expired, Cancelled) and closed before <paramref name="closedBefore"/>.
    /// Their attachments and e-mail rows go with them (cascade). Accepted requests are never touched. Returns the number of requests.
    /// </summary>
    Task<int> PurgeFinishedAsync(DateTimeOffset closedBefore, CancellationToken cancellationToken);

    /// <summary>Deletes the e-mail rows (not the ContactAccepted ones, so an accepted request keeps showing Failed) that failed for good before <paramref name="failedBefore"/> (SEC-011-03: a failed row is a record, not an archive). Returns the number of rows.</summary>
    Task<int> PurgeFailedMailsAsync(DateTimeOffset failedBefore, CancellationToken cancellationToken);
}

/// <summary>One pass of the expiry worker: stores the due expiries, purges what is past retention and says when the next pass is due.</summary>
public interface IContactRequestExpiryPass
{
    /// <summary>Runs one pass. Returns when the next pass is due, or <see langword="null"/> when no request is open (the worker then waits for a signal only - no timer).</summary>
    Task<DateTimeOffset?> RunPassAsync(CancellationToken cancellationToken);
}

/// <summary>Wakes the expiry worker when a request was sent (it sleeps while nothing is open, so a paused serverless database is not woken for nothing).</summary>
public interface IContactRequestExpirySignal
{
    /// <summary>Tells the worker there is a new open request. Call it after the transaction committed. Never blocks.</summary>
    void Notify();
}

/// <summary>
/// The work of the <c>ContactRequestExpiryWorker</c> (FEAT-011 BR-5, Gate 2 Q3 = a). Readers already treat an overdue Open request as
/// Expired, to the minute; this pass only <b>stores</b> it and queues the "not accepted" e-mail:
/// <list type="number">
/// <item>due requests are expired in batches of <see cref="BatchSize"/>, each in one transaction: a conditional UPDATE per request
/// (a request someone answered in between is skipped and gets no mail) and one <c>ContactNotAccepted</c> row for each one stored;</item>
/// <item>then, while the database is awake anyway, finished requests that were not accepted and closed more than the retention period ago
/// (30 days) are deleted with their attachments and e-mails, and so are e-mail rows that failed for good before that time. Accepted
/// requests (the consent record) are never purged by age. The purge never schedules a wake-up of its own;</item>
/// <item>the next wake-up is the earliest expiry of an Open request plus <see cref="ContactRequestsOptions.ExpiryBatchDelay"/> or the moment the oldest purgeable row passes retention (whichever is first; SEC-011P3-01), so a burst
/// of expiries is one pass; with no open request there is none.</item>
/// </list>
/// </summary>
public sealed class ContactRequestExpiryService(
    IContactRequestExpiryStore store,
    IUnitOfWork unitOfWork,
    IContactRequestRepository requests,
    IEmailOutboxWriter mails,
    IEmailDispatchSignal mailSignal,
    IOptions<ContactRequestsOptions> options,
    TimeProvider time,
    MainMetrics metrics,
    ILogger<ContactRequestExpiryService> logger) : IContactRequestExpiryPass
{
    /// <summary>How many requests one transaction expires at most.</summary>
    internal const int BatchSize = 100;

    public async Task<DateTimeOffset?> RunPassAsync(CancellationToken cancellationToken)
    {
        var limits = options.Value;
        var now = time.GetUtcNow();

        var expired = 0;
        while (true)
        {
            var due = await store.GetDueAsync(now, BatchSize, cancellationToken);
            if (due.Count == 0)
            {
                break;
            }

            var stored = await ExpireBatchAsync(due, now, cancellationToken);
            expired += stored;
            if (stored > 0)
            {
                mailSignal.Notify();
            }

            // A short batch is the last one; a batch that stored nothing (every request was answered meanwhile) cannot return the same rows again.
            if (due.Count < BatchSize || stored == 0)
            {
                break;
            }
        }

        if (expired > 0)
        {
            metrics.ContactRequestExpired(expired);
            MainLog.ContactRequestsExpiredByWorker(logger, expired);
        }

        var cutoff = now - TimeSpan.FromDays(limits.RetentionDays);
        var purged = await store.PurgeFinishedAsync(cutoff, cancellationToken);
        var failedMails = await store.PurgeFailedMailsAsync(cutoff, cancellationToken);
        if (purged > 0 || failedMails > 0)
        {
            MainLog.ContactDataPurged(logger, purged, failedMails);
        }

        // The next wake-up is the earlier of: the first expiry of an Open request (plus the batch delay) and the moment the oldest purgeable
        // row passes retention. Nothing of either kind: no timer at all.
        DateTimeOffset? next = null;
        var earliest = await store.GetEarliestOpenExpiryAsync(cancellationToken);
        if (earliest is not null)
        {
            next = earliest.Value + limits.ExpiryBatchDelay;
        }

        var oldest = await store.GetOldestPurgeableAsync(cancellationToken);
        if (oldest is not null)
        {
            var purgeDue = oldest.Value + TimeSpan.FromDays(limits.RetentionDays);
            next = next is null || purgeDue < next ? purgeDue : next;
        }

        return next is null ? null : next > now ? next : now;
    }

    private async Task<int> ExpireBatchAsync(IReadOnlyList<DueRequest> due, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var stored = 0;

        await unitOfWork.RunAsync(
            async token =>
            {
                // The operation may run again after a transient fault: count from nothing every time.
                stored = 0;

                foreach (var request in due)
                {
                    if (await requests.TryExpireAsync(request.Id, now, token))
                    {
                        mails.Queue(EmailKind.ContactNotAccepted, request.RequesterId, null, request.Id, now);
                        stored++;
                    }
                }

                if (stored > 0)
                {
                    await unitOfWork.SaveChangesAsync(token);
                }

                return stored > 0;
            },
            cancellationToken);

        return stored;
    }
}
