using Microsoft.EntityFrameworkCore;

namespace Auth.Infrastructure.Persistence;

internal sealed class EfTransactionRunner(AuthDbContext db) : ITransactionRunner
{
    public Task RunAsync(Func<CancellationToken, Task<bool>> operation, CancellationToken cancellationToken)
    {
        var strategy = db.Database.CreateExecutionStrategy();

        return strategy.ExecuteAsync(async attemptToken =>
        {
            // A retried attempt must not re-save entities that a failed attempt left tracked.
            db.ChangeTracker.Clear();

            await using var transaction = await db.Database.BeginTransactionAsync(attemptToken);
            if (await operation(attemptToken))
            {
                await transaction.CommitAsync(attemptToken);
            }
            else
            {
                await transaction.RollbackAsync(attemptToken);
            }
        }, cancellationToken);
    }
}
