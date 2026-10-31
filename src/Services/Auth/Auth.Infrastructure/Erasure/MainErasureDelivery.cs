using Auth.Infrastructure.Audit;
using Auth.Infrastructure.DeletionConfirmations;
using Microsoft.Extensions.Options;

namespace Auth.Infrastructure.Erasure;

/// <summary>
/// One delivery attempt: calls Main and records the result on the <c>UserErasures</c> row. A success sets <c>MainErasedAt</c> (and
/// clears <c>NextAttemptAt</c>); a failure counts the attempt and schedules the next one with the backoff table. The inline call of the
/// deletion request and the retrier both use it, so the bookkeeping is in one place. A success also wakes the deletion confirmation
/// dispatcher (FEAT-012).
/// </summary>
public sealed class MainErasureDelivery(
    IMainErasureClient client,
    IPendingErasureStore pendingRows,
    AuthAudit audit,
    IOptions<ErasureOptions> options,
    IDeletionConfirmationSignal confirmationSignal,
    TimeProvider timeProvider) : IMainErasureDelivery
{
    public async Task<bool> TryDeliverAsync(Guid userId, CancellationToken cancellationToken)
    {
        var pending = await pendingRows.GetPendingAsync(userId, cancellationToken);
        if (pending is null)
        {
            // Nothing to deliver: Main confirmed already (or there is no such erasure).
            return true;
        }

        var result = await client.EraseAsync(userId, cancellationToken);
        var now = timeProvider.GetUtcNow();

        if (result.Succeeded)
        {
            await pendingRows.MarkDoneAsync(userId, now, cancellationToken);
            audit.UserErasureConfirmedByMain(userId, pending.Attempts + 1);

            // The confirmation e-mail (if one is stored) became due in the same transaction; wake its dispatcher. Never blocks, never throws.
            confirmationSignal.Notify();
            return true;
        }

        var kind = result.Failure ?? DeliveryFailureKind.HttpStatus;
        var attempt = pending.Attempts + 1;
        var wait = options.Value.BackoffAfter(attempt);
        await pendingRows.RecordFailureAsync(userId, kind, now + wait, cancellationToken);
        audit.UserErasureDeliveryFailed(userId, attempt, kind, (long)wait.TotalSeconds);
        return false;
    }
}
