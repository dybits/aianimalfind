using Main.Application.Abstractions;
using Main.Application.Email;
using Main.Application.Observability;
using Main.Application.Results;
using Microsoft.Extensions.Logging;

namespace Main.Application.ContactRequests.Withdraw;

/// <summary><c>POST /api/my/contact-requests/{id}/withdraw</c> (A5): the requester takes back an Open request.</summary>
/// <param name="UserId">The token <c>sub</c>; must be the requester, otherwise the answer is the same 404 as for an unknown request.</param>
/// <param name="RequestId">The request from the route.</param>
public sealed record WithdrawContactRequestCommand(Guid UserId, Guid RequestId);

/// <summary>
/// Withdraws a request in one transaction. Only the requester may (the author and everyone else get the same 404 as for an unknown id).
/// Only an Open request changes: it becomes Cancelled/Withdrawn and starts the same 24 hour cool-down as every other end; a request that
/// ended already answers 200 <c>changed = false</c> with its current status, so a repeated call is harmless. The author is not told (A5),
/// so no e-mail is queued. An overdue request is stored as Expired first (with its "not accepted" e-mail) and reported as it is. A save
/// that loses against a concurrent change is read again once, which then finds the final state.
/// </summary>
public sealed class WithdrawContactRequestHandler(
    IUnitOfWork unitOfWork,
    IContactRequestRepository requests,
    IContactRequestQueries queries,
    IEmailOutboxWriter mails,
    IEmailDispatchSignal signal,
    TimeProvider time,
    MainMetrics metrics,
    ILogger<WithdrawContactRequestHandler> logger)
{
    private const int MaxAttempts = 2;

    public async Task<OperationResult<ContactAnswer>> HandleAsync(WithdrawContactRequestCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        try
        {
            if (await queries.IsAccountErasedAsync(command.UserId, cancellationToken))
            {
                return OperationResult<ContactAnswer>.Unauthorized(ResultCodes.AccountDeleted);
            }

            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    return await TryOnceAsync(command, cancellationToken);
                }
                catch (ListingConcurrencyException) when (attempt < MaxAttempts)
                {
                    // Someone changed the request between the read and the save: read it again, it is final by now.
                }
            }
        }
        catch (ListingConcurrencyException)
        {
            return OperationResult<ContactAnswer>.Conflict(ResultCodes.TryAgain);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            MainLog.ContactRequestFailed(logger, command.UserId, exception.GetType().Name);
            return OperationResult<ContactAnswer>.Unavailable(ResultCodes.DatabaseUnavailable);
        }
    }

    private async Task<OperationResult<ContactAnswer>> TryOnceAsync(WithdrawContactRequestCommand command, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        ContactAnswer? answer = null;
        var changed = false;
        var expiredId = (Guid?)null;

        await unitOfWork.RunAsync(
            async token =>
            {
                answer = null;
                changed = false;
                expiredId = null;

                var request = await requests.GetForUpdateAsync(command.RequestId, token);
                if (request is null || request.RequesterId != command.UserId)
                {
                    return false;
                }

                if (ContactRequestExpiry.MaterialiseIfDue(request, now, mails))
                {
                    expiredId = request.Id;
                }

                changed = request.Withdraw(now);
                if (changed || expiredId is not null)
                {
                    await unitOfWork.SaveChangesAsync(token);
                }

                var status = ContactRequestViewMapper.RequesterStatus(request.EffectiveStatus(now), request.CancelReason);

                // A request that was accepted cannot be withdrawn; say how the caller's own e-mail is doing (the counterpart's is never reported).
                var delivery = status == ContactStatusView.Accepted
                    ? ContactRequestViewMapper.DeliveryOf(await queries.GetEmailDeliveryAsync([request.Id], command.UserId, token), request.Id)
                    : null;
                answer = new ContactAnswer(status, changed, delivery);
                return changed || expiredId is not null;
            },
            cancellationToken);

        if (answer is null)
        {
            // Unknown, or the caller is not the requester: one answer for both.
            return OperationResult<ContactAnswer>.NotFound(ResultCodes.ContactRequestNotFound);
        }

        if (expiredId is { } expired)
        {
            MainLog.ContactRequestExpired(logger, expired);
            signal.Notify();
        }

        if (changed)
        {
            metrics.ContactRequestCancelled(Main.Domain.ContactRequests.CancelReason.Withdrawn.ToString());
            MainLog.ContactRequestWithdrawn(logger, command.RequestId, command.UserId);
        }

        return OperationResult<ContactAnswer>.Ok(answer);
    }
}
