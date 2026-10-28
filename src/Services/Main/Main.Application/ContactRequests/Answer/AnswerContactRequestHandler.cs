using Main.Application.Abstractions;
using Main.Application.Email;
using Main.Application.Observability;
using Main.Application.Results;
using Main.Domain.Authors;
using Main.Domain.ContactRequests;
using Main.Domain.Email;
using Microsoft.Extensions.Logging;

namespace Main.Application.ContactRequests.Answer;

/// <summary><c>POST /api/my/contact-requests/{id}/accept</c> (US-2): the author agrees to exchange e-mail addresses.</summary>
/// <param name="UserId">The token <c>sub</c>; must be the author of the request, otherwise the answer is the same 404 as for an unknown request.</param>
/// <param name="Email">The token <c>email</c>: the author's account address, taken over into the author snapshot before the mails are queued (A2). Personal data: never logged.</param>
/// <param name="RequestId">The request from the route.</param>
public sealed record AcceptContactRequestCommand(Guid UserId, string Email, Guid RequestId)
{
    /// <summary>Hides the address from any accidental log or dump.</summary>
    public override string ToString() => "[redacted]";
}

/// <summary><c>POST /api/my/contact-requests/{id}/decline</c> (US-2): the author says no. The requester is only told "not accepted", like for an expiry.</summary>
/// <param name="UserId">The token <c>sub</c>; must be the author of the request.</param>
/// <param name="RequestId">The request from the route.</param>
public sealed record DeclineContactRequestCommand(Guid UserId, Guid RequestId);

/// <summary>Which answer the author gives.</summary>
public enum ContactAnswerKind
{
    Accept = 1,
    Decline = 2,
}

/// <summary>
/// Accept and decline in one transaction (US-2, ADR-0022). Only the author may answer (by the token <c>sub</c>; the requester, a stranger, a
/// Moderator and an Admin get the same 404 as for an unknown id). The answer is one conditional UPDATE, so two tabs or two clicks at the
/// same moment cannot both win: the loser reads the request again and answers <c>changed = false</c> with the current status and queues
/// nothing. Rules:
/// <list type="bullet">
/// <item><b>Accept</b> refreshes the author's address snapshot from the token (A2), then updates only while the request is Open, not past its
/// expiry, the target listing is Active and at least one attached listing is Active (defence in depth next to the listing lock and the
/// lifecycle hooks). It writes the consent time (<c>AcceptedAt = now</c>) and exactly two <c>ContactAccepted</c> rows, one per party.</item>
/// <item><b>Safety net:</b> an accept that finds the target or every attached listing no longer Active cancels the request
/// (<c>TargetUnavailable</c> / <c>AttachmentsUnavailable</c>), queues the "not accepted" mail to the requester and answers as for an
/// already ended request (<c>changed = false</c>, status Cancelled).</item>
/// <item><b>Decline</b> writes the closing time and one <c>ContactNotAccepted</c> row - the same mail as an expiry or a cancellation.</item>
/// <item>An Open request past its expiry is stored as Expired (with the same mail) and reported as it is; the answer never wins against the clock.</item>
/// </list>
/// </summary>
public sealed class AnswerContactRequestHandler(
    IUnitOfWork unitOfWork,
    IContactRequestRepository requests,
    IContactRequestQueries queries,
    IAuthorDirectory authors,
    IEmailOutboxWriter mails,
    IEmailDispatchSignal signal,
    TimeProvider time,
    MainMetrics metrics,
    ILogger<AnswerContactRequestHandler> logger)
{
    private const int MaxAttempts = 2;

    public async Task<OperationResult<ContactAnswer>> HandleAsync(ContactAnswerKind kind, Guid userId, string? email, Guid requestId, CancellationToken cancellationToken)
    {
        if (!Enum.IsDefined(kind) || (kind == ContactAnswerKind.Accept && string.IsNullOrWhiteSpace(email)))
        {
            throw new ArgumentException("An accept needs the author's address from the token.", nameof(email));
        }

        try
        {
            if (await queries.IsAccountErasedAsync(userId, cancellationToken))
            {
                return OperationResult<ContactAnswer>.Unauthorized(ResultCodes.AccountDeleted);
            }

            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    return await TryOnceAsync(kind, userId, email, requestId, cancellationToken);
                }
                catch (ListingConcurrencyException) when (attempt < MaxAttempts)
                {
                    // The state changed between the checks and the statement: read it again, it is settled by now.
                }
            }
        }
        catch (AccountErasedException)
        {
            MainLog.ErasedAccountWriteRefused(logger, userId, "contact-answer");
            return OperationResult<ContactAnswer>.Unauthorized(ResultCodes.AccountDeleted);
        }
        catch (ListingConcurrencyException)
        {
            return OperationResult<ContactAnswer>.Conflict(ResultCodes.TryAgain);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            MainLog.ContactRequestFailed(logger, userId, exception.GetType().Name);
            return OperationResult<ContactAnswer>.Unavailable(ResultCodes.DatabaseUnavailable);
        }
    }

    private async Task<OperationResult<ContactAnswer>> TryOnceAsync(ContactAnswerKind kind, Guid userId, string? email, Guid requestId, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        Result? result = null;

        await unitOfWork.RunAsync(
            async token =>
            {
                result = null;

                var header = await requests.GetHeaderAsync(requestId, token);
                if (header is null || header.AuthorId != userId)
                {
                    // Unknown, or not the author: one answer for both. Nothing is changed, not even an overdue expiry.
                    return false;
                }

                var outcome = new Result();

                if (header.Status == ContactRequestStatus.Open && now >= header.ExpiresAt)
                {
                    // Too late: the clock won. Store the expiry (and its mail) and report it.
                    if (await requests.TryExpireAsync(requestId, now, token))
                    {
                        mails.Queue(EmailKind.ContactNotAccepted, header.RequesterId, null, requestId, now);
                        await unitOfWork.SaveChangesAsync(token);
                        outcome.Expired = true;
                    }
                }
                else if (header.Status == ContactRequestStatus.Open)
                {
                    if (kind == ContactAnswerKind.Accept)
                    {
                        await AcceptAsync(header, email!, now, outcome, token);
                    }
                    else if (await requests.TryDeclineAsync(requestId, now, token))
                    {
                        mails.Queue(EmailKind.ContactNotAccepted, header.RequesterId, null, requestId, now);
                        await unitOfWork.SaveChangesAsync(token);
                        outcome.Changed = true;
                        outcome.Status = ContactStatusView.Declined;
                    }
                }

                if (!outcome.Changed)
                {
                    // Nothing was changed by this call: report what the request is now (a race loser sees the winner's result).
                    // Status is always set before the closure returns: by the winning branch, or here from the current header.
                    var current = await requests.GetHeaderAsync(requestId, token) ?? header;
                    outcome.Status = ContactRequestViewMapper.AuthorStatus(current.EffectiveStatus(now));
                    if (outcome.Status == ContactStatusView.Accepted)
                    {
                        var delivery = await queries.GetEmailDeliveryAsync([requestId], userId, token);
                        outcome.Delivery = delivery.TryGetValue(requestId, out var state) ? state : EmailDeliveryState.Sent;
                    }
                }

                result = outcome;
                return outcome.Changed || outcome.Expired || outcome.CancelledBy is not null;
            },
            cancellationToken);

        if (result is not { } done)
        {
            return OperationResult<ContactAnswer>.NotFound(ResultCodes.ContactRequestNotFound);
        }

        if (done.Changed || done.Expired || done.CancelledBy is not null)
        {
            signal.Notify();
        }

        if (done.Expired)
        {
            metrics.ContactRequestExpired();
            MainLog.ContactRequestExpired(logger, requestId);
        }

        if (done.CancelledBy is { } reason)
        {
            metrics.ContactRequestCancelled(reason.ToString());
            MainLog.ContactRequestCancelledAtAnswer(logger, requestId, reason);
        }

        if (done is { Changed: true, Status: ContactStatusView.Accepted })
        {
            metrics.ContactRequestAccepted();
            MainLog.ContactRequestAccepted(logger, requestId, userId);
        }
        else if (done.Changed)
        {
            metrics.ContactRequestDeclined();
            MainLog.ContactRequestDeclined(logger, requestId, userId);
        }

        return OperationResult<ContactAnswer>.Ok(new ContactAnswer(done.Status, done.Changed, done.Delivery));
    }

    private async Task AcceptAsync(ContactRequestHeader header, string email, DateTimeOffset now, Result outcome, CancellationToken token)
    {
        // The author's own address is read from the snapshot when the mail goes out, so it must be the one of this token (A2).
        await authors.UpsertAsync(header.AuthorId, email, now, token);

        if (await requests.TryAcceptAsync(header.Id, now, token))
        {
            // Exactly two rows, one per party; each names the other one's address (looked up at send time, never stored).
            mails.Queue(EmailKind.ContactAccepted, header.AuthorId, header.RequesterId, header.Id, now);
            mails.Queue(EmailKind.ContactAccepted, header.RequesterId, header.AuthorId, header.Id, now);
            await unitOfWork.SaveChangesAsync(token);
            outcome.Changed = true;
            outcome.Status = ContactStatusView.Accepted;
            outcome.Delivery = EmailDeliveryState.Pending;
            return;
        }

        // The statement matched nothing. Find out why: someone answered first (nothing to do), or the target / every attached listing left Active.
        var current = await requests.GetHeaderAsync(header.Id, token);
        if (current is null || current.Status != ContactRequestStatus.Open || now >= current.ExpiresAt)
        {
            return;
        }

        var targetAvailable = (await queries.GetAvailableListingIdsAsync([current.TargetListingId], token)).Contains(current.TargetListingId);
        CancelReason reason;
        if (!targetAvailable)
        {
            reason = CancelReason.TargetUnavailable;
        }
        else
        {
            var attached = await requests.GetAttachedListingIdsAsync(header.Id, token);
            var available = attached.Count == 0 ? new HashSet<Guid>() : await queries.GetAvailableListingIdsAsync(attached, token);
            if (available.Count > 0)
            {
                // Everything is fine now: the statement lost against a change that was undone. Run the whole answer again.
                throw new ListingConcurrencyException();
            }

            reason = CancelReason.AttachmentsUnavailable;
        }

        if (await requests.TryCancelAsync(header.Id, reason, now, token))
        {
            mails.Queue(EmailKind.ContactNotAccepted, header.RequesterId, null, header.Id, now);
            await unitOfWork.SaveChangesAsync(token);
            outcome.CancelledBy = reason;
        }
    }

    /// <summary>What one attempt did, for the work after the commit and the answer.</summary>
    private sealed class Result
    {
        public bool Changed { get; set; }

        public bool Expired { get; set; }

        public CancelReason? CancelledBy { get; set; }

        public ContactStatusView Status { get; set; }

        public EmailDeliveryState? Delivery { get; set; }
    }
}

/// <summary>Accept: see <see cref="AnswerContactRequestHandler"/>.</summary>
public sealed class AcceptContactRequestHandler(AnswerContactRequestHandler answer)
{
    public Task<OperationResult<ContactAnswer>> HandleAsync(AcceptContactRequestCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        return answer.HandleAsync(ContactAnswerKind.Accept, command.UserId, command.Email, command.RequestId, cancellationToken);
    }
}

/// <summary>Decline: see <see cref="AnswerContactRequestHandler"/>.</summary>
public sealed class DeclineContactRequestHandler(AnswerContactRequestHandler answer)
{
    public Task<OperationResult<ContactAnswer>> HandleAsync(DeclineContactRequestCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        return answer.HandleAsync(ContactAnswerKind.Decline, command.UserId, null, command.RequestId, cancellationToken);
    }
}
