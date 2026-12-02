using AIAnimalFind.Email;
using Main.Application.MatchEmails;
using Main.Application.Observability;
using Main.Domain.Email;
using Main.Domain.MatchNotices;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Main.Application.Email;

/// <summary>
/// One pass of the e-mail dispatcher (FEAT-011, ADR-0023). Takes the due outbox rows within the send budget (<see cref="EmailSendThrottle"/>),
/// reads the address from <c>Authors</c> <b>at send time</b>, renders, sends and records the outcome:
/// <list type="bullet">
/// <item>sent: the row is deleted - nothing is kept;</item>
/// <item>the recipient (or the counterpart) was erased or the request is gone: the row is deleted <b>without sending</b>;</item>
/// <item>the provider asked to slow down: sending pauses and the row is rescheduled at the provider's time, no failure counted;</item>
/// <item>a temporary failure: the next attempt follows the backoff table, the last step repeats;</item>
/// <item>a permanent failure: the row stays with a code and the time and is never retried.</item>
/// </list>
/// Order is ContactAccepted first, the other contact kinds next, then the retention warning (FEAT-028), then the match e-mails (chip before AI), oldest first within a kind (FEAT-025).
/// The retention warning is read at send time like the others (the author's Closed listings in the seven-day window) and is dropped as <c>listing-ended</c> (nothing left in the window),
/// <c>author-erased</c> or <c>unverified</c>; after the send the listings are stamped and the row deleted in one transaction, and a refusal by the provider stamps them as warned-for-good (never deleted earlier than a week later). No address, subject, title or body is ever logged or used as a metric tag.
/// </summary>
public sealed class EmailDispatchService(
    IEmailOutboxStore store,
    IEmailAddressLookup addresses,
    IEmailContextLookup contexts,
    IMatchMailContextLookup matchContexts,
    EmailTemplateRenderer renderer,
    IEmailSender sender,
    EmailSendThrottle throttle,
    IOptions<EmailOptions> options,
    TimeProvider time,
    MainMetrics metrics,
    ILogger<EmailDispatchService> logger,
    IRetentionMailContextLookup? retentionContexts = null,
    IRetentionNoticeStore? retentionNotices = null) : IEmailDispatchPass
{
    /// <summary>How many rows one pass takes at most (the send budget is usually lower).</summary>
    internal const int BatchSize = 10;

    /// <summary>A mail pending longer than this raises the pending log line to a warning.</summary>
    internal static readonly TimeSpan WarnAfter = TimeSpan.FromHours(1);

    /// <summary>
    /// Sends what is due and allowed, refreshes the gauges and the log line, and returns when the next pass is due
    /// (<see langword="null"/> when nothing is pending: the dispatcher then sleeps until a signal).
    /// </summary>
    public async Task<DateTimeOffset?> RunPassAsync(CancellationToken cancellationToken)
    {
        var settings = options.Value;

        var now = time.GetUtcNow();
        var allowance = throttle.Allowance(now);
        IReadOnlyList<DueEmail> claimed = allowance > 0
            ? await store.ClaimDueAsync(now, settings.LeaseDuration, Math.Min(allowance, BatchSize), cancellationToken)
            : [];

        // A pass never outlives the lease it took (the options guarantee LeaseDuration > MaxPassDuration): when the cap is reached the
        // rest of the claimed rows is left to their leases and the next pass takes them.
        using var cap = new CancellationTokenSource(EmailOptions.MaxPassDuration, time);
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
                        await PostponeAsync(claimed[rest], pausedUntil, linked.Token);
                    }

                    break;
                }
            }
        }
        catch (OperationCanceledException) when (cap.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            MainLog.EmailPassCutOff(logger);
        }

        return await SummariseAsync(cancellationToken);
    }

    /// <summary>Handles one row. Returns the time sending is paused until when the provider asked to slow down, otherwise <see langword="null"/>.</summary>
    private async Task<DateTimeOffset?> ProcessAsync(DueEmail email, EmailOptions settings, CancellationToken cancellationToken)
    {
        var kind = email.Kind.ToString();

        var recipient = await addresses.FindAddressAsync(email.RecipientUserId, cancellationToken);
        if (recipient is null)
        {
            await DropAsync(email, "author-erased", cancellationToken);
            return null;
        }

        string? counterpart = null;
        if (email.Kind == EmailKind.ContactAccepted)
        {
            if (email.CounterpartUserId is not { } counterpartId)
            {
                await FailPermanentlyAsync(email, "invalid-row", cancellationToken);
                return null;
            }

            counterpart = await addresses.FindAddressAsync(counterpartId, cancellationToken);
            if (counterpart is null)
            {
                await DropAsync(email, "counterpart-erased", cancellationToken);
                return null;
            }
        }

        MatchMailContext? matchContext = null;
        if (EmailOutboxItem.IsMatchKind(email.Kind))
        {
            var found = email.MatchNoticeId is { } noticeId ? await matchContexts.FindAsync(noticeId, cancellationToken) : null;
            if (found is null)
            {
                await DropAsync(email, "match-ended", cancellationToken);
                return null;
            }

            // Eligibility is asked again just before the send: a listing that was closed, deleted or removed, an account that was erased or a mail that was
            // switched off after the row was queued stops the mail (the chip mail is a service notice and ignores the choice, as at queue time).
            var decision = MatchNoticeEligibility.Evaluate(email.Kind == EmailKind.MatchChip ? MatchNoticeSource.Chip : MatchNoticeSource.Ai, found.Facts, atSend: true);
            if (decision.SkipReason is { } skip)
            {
                await DropAsync(email, DropReasonOf(skip), cancellationToken);
                return null;
            }

            if (decision.Hold)
            {
                await DropAsync(email, "unverified", cancellationToken);
                return null;
            }

            matchContext = found.Context;
        }

        RetentionMailContext? retentionContext = null;
        if (email.Kind == EmailKind.ListingRetentionWarning)
        {
            if (retentionContexts is null || retentionNotices is null)
            {
                await FailPermanentlyAsync(email, "unsupported-kind", cancellationToken, recordRetentionNotice: false);
                return null;
            }

            retentionContext = await retentionContexts.FindAsync(email.RecipientUserId, time.GetUtcNow(), cancellationToken);
            if (retentionContext is null)
            {
                // Everything in the window was reopened, deleted or warned already: nothing to say.
                await DropAsync(email, "listing-ended", cancellationToken);
                return null;
            }

            if (!retentionContext.Verified)
            {
                await DropAsync(email, "unverified", cancellationToken);
                return null;
            }
        }

        EmailContext? context = null;
        if (email.Kind != EmailKind.ContactNotAcceptedNeutral && matchContext is null && retentionContext is null)
        {
            context = email.ContactRequestId is { } requestId ? await contexts.FindAsync(requestId, email.Kind, cancellationToken) : null;
            if (context is null)
            {
                await DropAsync(email, "request-ended", cancellationToken);
                return null;
            }
        }

        EmailMessage message;
        try
        {
            message = renderer.Render(email, recipient, counterpart, context, matchContext, retentionContext);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException)
        {
            var code = exception is NotSupportedException ? "unsupported-kind" : "invalid-message";
            if (email.Kind == EmailKind.ListingRetentionWarning)
            {
                // A warning that cannot be built would be queued again by every hourly pass and fail the same way: the listings are stamped like after a refused address
                // (date at least a week away, out of the window), so the loop is bounded.
                MainLog.RetentionWarningUnbuildable(logger, email.RecipientUserId, code);
            }

            await FailPermanentlyAsync(email, code, cancellationToken, recordRetentionNotice: true);
            return null;
        }

        if (email.Kind == EmailKind.ContactAccepted && email.CounterpartUserId is { } counterpartUser
            && !await addresses.AreAllLiveAsync([email.RecipientUserId, counterpartUser], cancellationToken))
        {
            // One of the two accounts was erased after the addresses were read: the mail names the other person's address, so it must not leave.
            await DropAsync(email, "party-erased", cancellationToken);
            return null;
        }

        var result = await SendAsync(message, cancellationToken);
        var attempt = email.Attempts + 1;
        var sentAt = time.GetUtcNow();

        switch (result.Outcome)
        {
            case EmailSendOutcome.Sent:
                throttle.Record(sentAt);
                if (retentionContext is not null)
                {
                    await CompleteRetentionWarningAsync(email, retentionContext, sentAt, cancellationToken);
                }
                else
                {
                    await CompleteAsync(email, cancellationToken);
                }

                metrics.EmailSent(kind);
                MainLog.EmailSent(logger, email.MessageId, kind, attempt);
                return null;

            case EmailSendOutcome.Throttled:
                var wait = result.RetryAfter ?? TimeSpan.FromMinutes(1);
                var until = sentAt + wait;
                throttle.PauseUntil(until);
                await PostponeAsync(email, until, cancellationToken);
                metrics.EmailThrottled();
                var waitSeconds = (int)Math.Ceiling(wait.TotalSeconds);
                MainLog.EmailThrottled(logger, waitSeconds);
                return until;

            case EmailSendOutcome.PermanentFailure:
                throttle.Record(sentAt);
                await FailPermanentlyAsync(email, result.Code ?? "permanent", cancellationToken, recordRetentionNotice: true);
                return null;

            default:
                throttle.Record(sentAt);
                var code = result.Code ?? "transient";
                var retryIn = settings.BackoffAfter(attempt);
                NoteLease(email, await store.RecordFailureAsync(email.Id, email.LeaseUntil, sentAt + retryIn, code, cancellationToken));
                metrics.EmailFailed(kind, permanent: false);
                var retrySeconds = (int)retryIn.TotalSeconds;
                MainLog.EmailFailed(logger, email.MessageId, kind, code, attempt, retrySeconds);
                return null;
        }
    }

    private static string DropReasonOf(MatchSkipReason reason) => reason switch
    {
        MatchSkipReason.NotEligible => "listing-ended",
        MatchSkipReason.RecipientErased => "author-erased",
        MatchSkipReason.OptedOut => "opted-out",
        MatchSkipReason.Dismissed => "dismissed",
        _ => "not-eligible",
    };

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
            return EmailSendResult.TransientFailure("sender-exception");
        }
    }

    private async Task CompleteAsync(DueEmail email, CancellationToken cancellationToken) =>
        NoteLease(email, await store.CompleteAsync(email.Id, email.LeaseUntil, cancellationToken));

    private async Task PostponeAsync(DueEmail email, DateTimeOffset until, CancellationToken cancellationToken) =>
        NoteLease(email, await store.PostponeAsync(email.Id, email.LeaseUntil, until, cancellationToken));

    /// <summary>A store call that matched no row means this dispatcher no longer holds the lease: the result is not recorded and nothing throws.</summary>
    private void NoteLease(DueEmail email, bool applied)
    {
        if (!applied)
        {
            var kind = email.Kind.ToString();
            MainLog.EmailLeaseLost(logger, email.MessageId, kind);
        }
    }

    private async Task DropAsync(DueEmail email, string reason, CancellationToken cancellationToken)
    {
        await CompleteAsync(email, cancellationToken);
        metrics.EmailDropped(reason);
        var kind = email.Kind.ToString();
        MainLog.EmailDropped(logger, email.MessageId, kind, reason);
    }

    /// <summary>
    /// The warning was sent: stamps the listings it covered and deletes the row in one transaction. If the stamp cannot be written (a listing kept changing, the database failed) the row is
    /// still removed, so the author is not mailed twice for the same send; the listings are then warned again by the next retention pass.
    /// </summary>
    private async Task CompleteRetentionWarningAsync(DueEmail email, RetentionMailContext context, DateTimeOffset sentAt, CancellationToken cancellationToken)
    {
        try
        {
            NoteLease(email, await retentionNotices!.CompleteSentAsync(email, context.AllListingIds, sentAt, cancellationToken));
            metrics.RetentionNoticeRecorded(RetentionNoticeResult.Sent);
            MainLog.RetentionNoticeRecorded(logger, email.RecipientUserId, context.AllListingIds.Count, RetentionNoticeResult.Sent);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            MainLog.RetentionNoticeNotRecorded(logger, email.RecipientUserId, exception.GetType().Name);
            await CompleteAsync(email, cancellationToken);
        }
    }

    private async Task FailPermanentlyAsync(DueEmail email, string code, CancellationToken cancellationToken, bool recordRetentionNotice = false)
    {
        var kind = email.Kind.ToString();
        if (recordRetentionNotice && email.Kind == EmailKind.ListingRetentionWarning && retentionNotices is not null)
        {
            // The provider refused the address for good: the listings count as warned (deleted no earlier than a week from now), like those of an author who cannot be mailed.
            var stamped = await retentionNotices.MarkFailedAsync(email.RecipientUserId, time.GetUtcNow(), cancellationToken);
            metrics.RetentionNoticeRecorded(RetentionNoticeResult.Failed);
            MainLog.RetentionNoticeRecorded(logger, email.RecipientUserId, stamped, RetentionNoticeResult.Failed);
        }

        NoteLease(email, await store.MarkPermanentlyFailedAsync(email.Id, email.LeaseUntil, time.GetUtcNow(), code, cancellationToken));
        metrics.EmailFailed(kind, permanent: true);
        MainLog.EmailFailedPermanently(logger, email.MessageId, kind, code);
    }

    private async Task<DateTimeOffset?> SummariseAsync(CancellationToken cancellationToken)
    {
        var summary = await store.GetSummaryAsync(cancellationToken);
        var now = time.GetUtcNow();
        var age = summary.Oldest is { } oldest && now > oldest ? now - oldest : TimeSpan.Zero;

        metrics.SetEmailOutbox(summary.Pending, age);
        if (summary.Pending == 0)
        {
            return null;
        }

        var level = age >= WarnAfter ? LogLevel.Warning : LogLevel.Information;
        var ageMinutes = (long)age.TotalMinutes;
        MainLog.EmailsPending(logger, level, summary.Pending, ageMinutes);

        var due = summary.EarliestWake ?? now;
        var available = throttle.NextAvailableAt(now);
        return due >= available ? due : available;
    }
}
