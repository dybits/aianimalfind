using AIAnimalFind.Email;
using Auth.Infrastructure.DeletionConfirmations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Auth.Infrastructure.Email;

/// <summary>
/// Restores the in-memory send budget from the database before Auth's first send after a start (FEAT-018, SEC-013-04): the send times of the last
/// hour seed the shared <see cref="EmailSendThrottle"/>, and a waiting deletion confirmation sets the reserve flag. Singleton, lazy (nothing runs at
/// host start so a resuming serverless database never blocks the startup probe), at most one attempt every 30 seconds, one restore at a time.
/// </summary>
internal sealed class AuthSendBudget(
    IServiceScopeFactory scopes,
    EmailSendThrottle throttle,
    IDeletionConfirmationBacklog backlog,
    TimeProvider time,
    ILogger<AuthSendBudget> logger) : IAuthSendBudget, IDisposable
{
    /// <summary>The pause between two restore attempts after a failure.</summary>
    internal static readonly TimeSpan RetryGap = TimeSpan.FromSeconds(30);

    private static readonly TimeSpan _hour = TimeSpan.FromHours(1);

    private readonly SemaphoreSlim _gate = new(1, 1);
    private volatile bool _restored;
    private DateTimeOffset _nextAttemptAt = DateTimeOffset.MinValue;

    /// <inheritdoc/>
    public void Dispose() => _gate.Dispose();

    /// <inheritdoc/>
    public async Task<bool> EnsureRestoredAsync(CancellationToken cancellationToken)
    {
        if (_restored)
        {
            return true;
        }

        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (_restored)
            {
                return true;
            }

            var now = time.GetUtcNow();
            if (now < _nextAttemptAt)
            {
                return false;
            }

            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var sends = await scope.ServiceProvider.GetRequiredService<IEmailSendLog>().LoadRecentAsync(now, cancellationToken);
                var summary = await scope.ServiceProvider.GetRequiredService<IDeletionConfirmationStore>().GetSummaryAsync(cancellationToken);

                throttle.Seed(sends.Where(sent => sent > now - _hour));
                // Set only when true: clearing is the job of the pass, so a restore never hides a reserve that was just set.
                if (summary.Due > 0)
                {
                    backlog.SetWaitingForBudget(true);
                }

                _restored = true;
                AuthSendBudgetLog.Restored(logger, sends.Count, summary.Due > 0);
                return true;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
#pragma warning disable CA1031 // By design: a store failure closes the budget (fail closed) and must not break the caller; only the exception type is logged.
            catch (Exception exception)
#pragma warning restore CA1031
            {
                _nextAttemptAt = now + RetryGap;
                AuthSendBudgetLog.RestoreFailed(logger, exception.GetType().Name);
                return false;
            }
        }
        finally
        {
            _gate.Release();
        }
    }
}
