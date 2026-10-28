using Main.Application.Abstractions;
using Main.Application.Email;
using Main.Application.Observability;
using Main.Domain.ContactRequests;
using Main.Domain.Email;
using Microsoft.Extensions.Logging;

namespace Main.Application.ContactRequests;

/// <summary>What <see cref="IContactRequestLifecycle.OnListingLeftActiveAsync"/> changed, for the work after the commit.</summary>
/// <param name="ListingId">The listing that left Active.</param>
/// <param name="CancelledAsTarget">Open requests about the listing that were cancelled.</param>
/// <param name="CancelledAsAttachment">Open requests that attached the listing and had no Active attached listing left, so they were cancelled.</param>
/// <param name="AcceptedRemoved">Accepted requests deleted because the owner deleted the listing (BR-8).</param>
/// <param name="MailsQueued">E-mails queued by the call (cancellations and expiries it stored).</param>
public readonly record struct ContactLifecycleOutcome(
    Guid ListingId,
    int CancelledAsTarget,
    int CancelledAsAttachment,
    int AcceptedRemoved,
    int MailsQueued);

/// <summary>
/// The one place that reacts when a listing leaves Active (FEAT-011, ADR-0022, BR-6, BR-8, BR-16): called by the owner's close and delete
/// and by the moderator's remove - and by nothing else; reopening or restoring never revives a request. It works inside the caller's
/// transaction and unit of work, so the change of the listing and the cancellation of its requests commit together.
/// </summary>
public interface IContactRequestLifecycle
{
    /// <summary>
    /// Cancels the Open requests about the listing (<c>TargetUnavailable</c>) and those whose attached listings are now all unavailable
    /// (<c>AttachmentsUnavailable</c>), queueing a "not accepted" e-mail to each requester; with <paramref name="ownerDeleted"/> also
    /// deletes the Accepted requests about it. Requests that are Open but overdue are stored as Expired instead. Nothing is saved: the
    /// caller's save writes it.
    /// </summary>
    Task<ContactLifecycleOutcome> OnListingLeftActiveAsync(Guid listingId, DateTimeOffset now, bool ownerDeleted, CancellationToken cancellationToken);

    /// <summary>The work that follows a commit: wakes the e-mail dispatcher, counts and logs. Call it only after the transaction committed.</summary>
    void Committed(ContactLifecycleOutcome outcome);
}

/// <inheritdoc cref="IContactRequestLifecycle"/>
public sealed class ContactRequestLifecycle(
    IUnitOfWork unitOfWork,
    IContactRequestRepository requests,
    IContactRequestQueries queries,
    IEmailOutboxWriter mails,
    IEmailDispatchSignal signal,
    MainMetrics metrics,
    ILogger<ContactRequestLifecycle> logger) : IContactRequestLifecycle
{
    public async Task<ContactLifecycleOutcome> OnListingLeftActiveAsync(Guid listingId, DateTimeOffset now, bool ownerDeleted, CancellationToken cancellationToken)
    {
        // Serialise with a send about this listing (it takes the same lock after the requester's): whatever was sent before is cancelled
        // below, whatever is sent after sees the listing as left. Not granted in time: the caller's answer is the retryable 409.
        if (!await unitOfWork.AcquireListingContactLockAsync(listingId, cancellationToken))
        {
            throw new ListingConcurrencyException();
        }

        var queued = 0;
        var asTarget = 0;
        var asAttachment = 0;

        foreach (var request in await requests.GetOpenForTargetAsync(listingId, cancellationToken))
        {
            if (ContactRequestExpiry.MaterialiseIfDue(request, now, mails))
            {
                queued++;
            }
            else if (request.Cancel(CancelReason.TargetUnavailable, now))
            {
                mails.Queue(EmailKind.ContactNotAccepted, request.RequesterId, null, request.Id, now);
                asTarget++;
                queued++;
            }
        }

        var attaching = await requests.GetOpenWithAttachmentAsync(listingId, cancellationToken);
        if (attaching.Count > 0)
        {
            // The listing is still stored as Active when this runs (the caller saves afterwards), so it is left out of the check by hand.
            var others = attaching.SelectMany(request => request.Attachments).Select(attachment => attachment.ListingId).Where(id => id != listingId).Distinct().ToList();
            var stillActive = others.Count == 0 ? new HashSet<Guid>() : await queries.GetAvailableListingIdsAsync(others, cancellationToken);

            foreach (var request in attaching)
            {
                if (ContactRequestExpiry.MaterialiseIfDue(request, now, mails))
                {
                    queued++;
                    continue;
                }

                if (request.Attachments.Any(attachment => attachment.ListingId != listingId && stillActive.Contains(attachment.ListingId)))
                {
                    continue;
                }

                if (request.Cancel(CancelReason.AttachmentsUnavailable, now))
                {
                    mails.Queue(EmailKind.ContactNotAccepted, request.RequesterId, null, request.Id, now);
                    asAttachment++;
                    queued++;
                }
            }
        }

        var removed = ownerDeleted ? await requests.DeleteAcceptedForTargetAsync(listingId, cancellationToken) : 0;

        return new ContactLifecycleOutcome(listingId, asTarget, asAttachment, removed, queued);
    }

    public void Committed(ContactLifecycleOutcome outcome)
    {
        if (outcome.MailsQueued > 0)
        {
            signal.Notify();
        }

        if (outcome.CancelledAsTarget > 0)
        {
            metrics.ContactRequestCancelled(CancelReason.TargetUnavailable.ToString(), outcome.CancelledAsTarget);
            MainLog.ContactRequestsCancelled(logger, outcome.ListingId, outcome.CancelledAsTarget, CancelReason.TargetUnavailable);
        }

        if (outcome.CancelledAsAttachment > 0)
        {
            metrics.ContactRequestCancelled(CancelReason.AttachmentsUnavailable.ToString(), outcome.CancelledAsAttachment);
            MainLog.ContactRequestsCancelled(logger, outcome.ListingId, outcome.CancelledAsAttachment, CancelReason.AttachmentsUnavailable);
        }

        if (outcome.AcceptedRemoved > 0)
        {
            MainLog.AcceptedContactRequestsRemoved(logger, outcome.ListingId, outcome.AcceptedRemoved);
        }
    }
}
