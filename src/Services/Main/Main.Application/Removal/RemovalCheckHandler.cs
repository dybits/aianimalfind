using Main.Application.Abstractions;
using Main.Application.Observability;
using Main.Application.Results;
using Microsoft.Extensions.Logging;

namespace Main.Application.Removal;

/// <summary>The answer of the removal check: whether Auth must keep the account, and the first reason found.</summary>
/// <param name="Keep"><see langword="true"/> when anything protects the account.</param>
/// <param name="Reason">The first reason in the order listing, contact request, verified in Main; <see cref="RemovalKeepReason.None"/> when not kept.</param>
public sealed record RemovalCheckResult(bool Keep, RemovalKeepReason Reason);

/// <summary>
/// <c>GET /internal/users/{userId}/removal-check</c> (FEAT-040, ADR-0043): Auth asks, read-only, whether Main holds anything that protects
/// an unverified account from the automatic removal. One transaction under the per-user lock that create, reopen, contact request and
/// erasure take; the lock is the first call, before any read. A lock that is not granted is a conflict (Auth reads it as "keep").
/// Nothing is written, and the transaction is rolled back (the operation returns <see langword="false"/>).
/// </summary>
public sealed class RemovalCheckHandler(IRemovalCheckStore store, IUnitOfWork unitOfWork, ILogger<RemovalCheckHandler> logger)
{
    public async Task<OperationResult<RemovalCheckResult>> HandleAsync(Guid userId, CancellationToken cancellationToken)
    {
        if (userId == Guid.Empty)
        {
            return OperationResult<RemovalCheckResult>.Invalid("userId", "userId.invalid");
        }

        RemovalCheckResult? answer = null;
        OperationResult<RemovalCheckResult>? denied = null;

        try
        {
            await unitOfWork.RunAsync(
                async token =>
                {
                    // The operation may run again after a transient fault: start from nothing every time.
                    answer = null;
                    denied = null;

                    if (!await unitOfWork.AcquireUserQuotaLockAsync(userId, token))
                    {
                        denied = OperationResult<RemovalCheckResult>.Conflict(ResultCodes.TryAgain);
                        return false;
                    }

                    answer = await AskAsync(userId, token);
                    return false;
                },
                cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            MainLog.DataAccessFailed(logger, exception.GetType().Name);
            return OperationResult<RemovalCheckResult>.Unavailable(ResultCodes.DatabaseUnavailable);
        }

        if (denied is not null)
        {
            return denied;
        }

        // Without an answer the call never says "unused": a missing answer is an error, never a clear "keep = false".
        return answer is null
            ? OperationResult<RemovalCheckResult>.Unavailable(ResultCodes.DatabaseUnavailable)
            : OperationResult<RemovalCheckResult>.Ok(answer);
    }

    private async Task<RemovalCheckResult> AskAsync(Guid userId, CancellationToken token)
    {
        if (await store.HasListingAsync(userId, token))
        {
            return new RemovalCheckResult(true, RemovalKeepReason.Listing);
        }

        if (await store.HasContactRequestAsync(userId, token))
        {
            return new RemovalCheckResult(true, RemovalKeepReason.ContactRequest);
        }

        return await store.IsVerifiedInMainAsync(userId, token)
            ? new RemovalCheckResult(true, RemovalKeepReason.VerifiedInMain)
            : new RemovalCheckResult(false, RemovalKeepReason.None);
    }
}
