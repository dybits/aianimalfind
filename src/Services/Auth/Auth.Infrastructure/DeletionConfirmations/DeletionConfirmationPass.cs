using AIAnimalFind.Email;
using Auth.Infrastructure.Audit;
using Auth.Infrastructure.Email;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Auth.Infrastructure.DeletionConfirmations;

/// <summary>One pass of the deletion confirmation dispatcher.</summary>
public interface IDeletionConfirmationPass
{
    /// <summary>
    /// Deletes what passed its hard stop, sends what is due and allowed, refreshes the gauges and the log line, and returns when the next pass is
    /// due (<see langword="null"/> when the table is empty: the dispatcher then sleeps until a signal).
    /// </summary>
    Task<DateTimeOffset?> RunPassAsync(CancellationToken cancellationToken);
}

/// <summary>
/// One pass of the deletion confirmation dispatcher (FEAT-012, ADR-0024; the pattern of Main's e-mail pass, ADR-0023):
/// <list type="number">
/// <item>the <b>hard stop</b> first: every row past <c>DeleteBy</c> is deleted and never sent (audit 1702: <c>SendWindowElapsed</c> when the erasure
/// completed, <c>ErasureNotCompleted</c> when Main never confirmed within 30 days);</item>
/// <item>takes the due rows within the send budget (1 per minute, 2 per hour: <see cref="EmailSendThrottle"/>) with a lease;</item>
/// <item>sent: the row is deleted, the address is gone; permanently rejected: deleted at once (1703); the provider asked to slow down: sending
/// pauses and the row is rescheduled, no failure counted (3703); a temporary failure: backoff, never past the hard stop (3702).</item>
/// </list>
/// No address, subject or text is ever logged or used as a metric tag; a thrown sender exception is never logged either.
/// </summary>
internal sealed class DeletionConfirmationPass(
    IDeletionConfirmationStore store,
    IEmailSender sender,
    EmailSendThrottle throttle,
    IAuthSendBudget sendBudget,
    IEmailSendLog sendLog,
    IOptions<DeletionConfirmationOptions> options,
    TimeProvider time,
    AuthAudit audit,
    ILogger<DeletionConfirmationPass> logger,
    IDeletionConfirmationBacklog? backlog = null) : IDeletionConfirmationPass
{
    /// <summary>How many rows one pass takes at most (the send budget is much lower).</summary>
    internal const int BatchSize = 10;

    /// <summary>The code recorded when the address cannot even be put into a message (the provider is never asked).</summary>
    internal const string InvalidAddressCode = "InvalidAddress";

    /// <summary>The code recorded when the sender threw instead of returning a result (nothing of the exception is kept).</summary>
    internal const string SenderExceptionCode = "SenderException";

    /// <inheritdoc/>
    public async Task<DateTimeOffset?> RunPassAsync(CancellationToken cancellationToken)
    {
        var settings = options.Value;

        // 1. The hard stop comes first: nothing past its deadline is ever sent.
        var now = time.GetUtcNow();
        foreach (var expired in await store.DeleteExpiredAsync(now, cancellationToken))
        {
            var reason = expired.ErasureCompletedAt is null
                ? DeletionConfirmationGiveUpReason.ErasureNotCompleted
                : DeletionConfirmationGiveUpReason.SendWindowElapsed;
            audit.DeletionConfirmationGivenUp(expired.UserId, expired.Attempts, expired.LastFailure, reason);
        }

        // 2. Claim what the send budget allows.
        var allowance = throttle.Allowance(now);
        IReadOnlyList<DueConfirmation> claimed = allowance > 0
            ? await store.ClaimDueAsync(now, settings.LeaseDuration, Math.Min(allowance, BatchSize), cancellationToken)
            : [];

        // A pass never outlives the lease it took (the options guarantee LeaseDuration > MaxPassDuration): when the cap is reached the rest of the
        // claimed rows is left to their leases and the next pass takes them.
        using var cap = new CancellationTokenSource(DeletionConfirmationOptions.MaxPassDuration, time);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, cap.Token);

        try
        {
            for (var index = 0; index < claimed.Count; index++)
            {
                linked.Token.ThrowIfCancellationRequested();

                if (await ProcessAsync(claimed[index], settings, linked.Token) is { } pausedUntil)
                {
                    // The provider asked to slow down: give the rest of the claimed rows back for the same time.
                    for (var rest = index + 1; rest < claimed.Count; rest++)
                    {
                        await store.PostponeAsync(claimed[rest].UserId, claimed[rest].LeaseUntil, pausedUntil, linked.Token);
                    }

                    break;
                }
            }
        }
        catch (OperationCanceledException) when (cap.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            // The pass was cut off at the cap: the unsent rows keep their leases and are taken again when those run out.
        }

        return await SummariseAsync(settings, cancellationToken);
    }

    /// <summary>Handles one row. Returns the time sending is paused until when the provider asked to slow down, otherwise <see langword="null"/>.</summary>
    private async Task<DateTimeOffset?> ProcessAsync(DueConfirmation row, DeletionConfirmationOptions settings, CancellationToken cancellationToken)
    {
        var attempt = row.Attempts + 1;

        EmailMessage message;
        try
        {
            message = DeletionConfirmationTemplate.Render(row.MessageId, row.Email, row.ErasureCompletedAt);
        }
        catch (ArgumentException)
        {
            // The address is not a plain single address: no provider could accept it, so there is nothing to retry. Nothing of the exception is logged.
            await store.CompleteAsync(row.UserId, row.LeaseUntil, cancellationToken);
            audit.DeletionConfirmationRejected(row.UserId, attempt, InvalidAddressCode);
            return null;
        }

        // The budget is shared with the verification mail (FEAT-013, ADR-0025): check and record in one atomic step before sending. A refusal
        // postpones this row and the rest of the claimed rows until the budget allows another send; nothing is sent and no attempt is counted.
        // FEAT-018 (SEC-013-04): until the persisted budget is restored nothing is sent (fail closed): postpone one minute.
        var acquiredAt = time.GetUtcNow();
        if (!await sendBudget.EnsureRestoredAsync(cancellationToken))
        {
            return await PostponeAsync(row, acquiredAt + TimeSpan.FromMinutes(1), cancellationToken);
        }

        if (!throttle.TryAcquire(acquiredAt, hourlyReserve: 0))
        {
            var available = throttle.NextAvailableAt(acquiredAt);
            var postponeUntil = available > acquiredAt ? available : acquiredAt + TimeSpan.FromMinutes(1);
            return await PostponeAsync(row, postponeUntil, cancellationToken);
        }

        // Record, then send: if the durable copy cannot be written nothing is sent and the row waits (the memory budget keeps the slot, fail closed).
        try
        {
            await sendLog.RecordAsync(acquiredAt, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            DeletionConfirmationLog.DataAccessFailed(logger, exception.GetType().Name);
            return await PostponeAsync(row, acquiredAt + TimeSpan.FromMinutes(1), cancellationToken);
        }

        var result = await SendAsync(message, cancellationToken);
        var sentAt = time.GetUtcNow();

        switch (result.Outcome)
        {
            case EmailSendOutcome.Sent:
                await store.CompleteAsync(row.UserId, row.LeaseUntil, cancellationToken);
                audit.DeletionConfirmationSent(row.UserId, attempt, (long)Math.Max(0, (sentAt - row.ErasureCompletedAt).TotalMinutes));
                return null;

            case EmailSendOutcome.Throttled:
                var wait = result.RetryAfter ?? TimeSpan.FromMinutes(1);
                var until = sentAt + wait;
                throttle.PauseUntil(until);
                await store.PostponeAsync(row.UserId, row.LeaseUntil, until, cancellationToken);
                audit.DeletionConfirmationThrottled();
                var waitSeconds = (long)Math.Ceiling(wait.TotalSeconds);
                DeletionConfirmationLog.Throttled(logger, row.UserId, waitSeconds);
                return until;

            case EmailSendOutcome.PermanentFailure:
                await store.CompleteAsync(row.UserId, row.LeaseUntil, cancellationToken);
                audit.DeletionConfirmationRejected(row.UserId, attempt, result.Code ?? "permanent");
                return null;

            default:
                var code = result.Code ?? "transient";

                // Never later than the hard stop: the stop deletes the row at DeleteBy whatever its next attempt says.
                var next = sentAt + settings.BackoffAfter(attempt);
                if (next > row.DeleteBy)
                {
                    next = row.DeleteBy;
                }

                await store.RecordFailureAsync(row.UserId, row.LeaseUntil, next, code, cancellationToken);
                var retrySeconds = (long)(next - sentAt).TotalSeconds;
                DeletionConfirmationLog.SendFailedTransiently(logger, row.UserId, attempt, code, retrySeconds);
                return null;
        }
    }

    private async Task<DateTimeOffset?> PostponeAsync(DueConfirmation row, DateTimeOffset until, CancellationToken cancellationToken)
    {
        await store.PostponeAsync(row.UserId, row.LeaseUntil, until, cancellationToken);
        return until;
    }

    /// <summary>The sender does not throw for a provider outcome; anything unexpected counts as a temporary failure (the cancellation of the host still stops the pass).</summary>
    private async Task<EmailSendResult> SendAsync(EmailMessage message, CancellationToken cancellationToken)
    {
        try
        {
            return await sender.SendAsync(message, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            // Nothing of the exception is logged: a custom sender could put an address in it.
            return EmailSendResult.TransientFailure(SenderExceptionCode);
        }
    }

    private async Task<DateTimeOffset?> SummariseAsync(DeletionConfirmationOptions settings, CancellationToken cancellationToken)
    {
        var summary = await store.GetSummaryAsync(cancellationToken);
        var now = time.GetUtcNow();
        var age = summary.OldestCompletedAt is { } oldest && now > oldest ? now - oldest : TimeSpan.Zero;

        audit.SetDeletionConfirmationPending(summary.Due, summary.Waiting, (long)age.TotalSeconds);

        // A confirmation that is due after this pass is waiting for the send budget: verification mail then leaves the last hourly send to it.
        backlog?.SetWaitingForBudget(summary.Due > 0);
        if (summary.Due + summary.Waiting == 0)
        {
            return null;
        }

        var level = age >= settings.WarnDueAfter ? LogLevel.Warning : LogLevel.Information;
        DeletionConfirmationLog.PassSummary(logger, level, summary.Due, summary.Waiting, (long)age.TotalMinutes);

        // The next wake-up is the earlier of the next due row (not before the send budget allows another send) and the next hard stop.
        DateTimeOffset? wake = summary.EarliestStop;
        if (summary.EarliestDue is { } due)
        {
            var available = throttle.NextAvailableAt(now);
            var dueWake = due >= available ? due : available;
            wake = wake is { } stop && stop < dueWake ? stop : dueWake;
        }

        return wake;
    }
}
