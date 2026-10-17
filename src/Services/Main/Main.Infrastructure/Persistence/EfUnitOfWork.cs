using System.Data;
using Main.Application.Abstractions;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Main.Infrastructure.Persistence;

/// <summary>
/// EF Core implementation of <see cref="IUnitOfWork"/>: the whole unit runs inside the connection's execution strategy (so a
/// serverless resume or a transient fault repeats it) and one transaction; the per-user quota lock is an application lock owned by
/// that transaction. The SQL is verified by the manual checks (session MA); the constant statement and the guards are unit-tested.
/// </summary>
internal sealed class EfUnitOfWork(MainDbContext db) : IUnitOfWork
{
    /// <summary>
    /// Constant SQL; the only variable part, the resource name, is a parameter built from a validated GUID. An exclusive application
    /// lock owned by the current transaction, 5 s wait. The return code of <c>sp_getapplock</c> (0 and 1 = granted, negative =
    /// timeout, cancelled, deadlock victim or error) comes back in <c>@result</c>.
    /// </summary>
    internal const string LockSql =
        "EXEC @result = sp_getapplock @Resource = @resource, @LockMode = N'Exclusive', @LockOwner = N'Transaction', @LockTimeout = 5000;";

    internal const string LockResourcePrefix = "main.listing-quota:";

    public Task RunAsync(Func<CancellationToken, Task<bool>> operation, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(operation);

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

    public async Task<bool> AcquireUserQuotaLockAsync(Guid userId, CancellationToken cancellationToken)
    {
        if (db.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException("The quota lock is owned by a transaction; none is open.");
        }

        var resource = new SqlParameter("@resource", SqlDbType.NVarChar, 255) { Value = LockResource(userId) };
        var result = new SqlParameter("@result", SqlDbType.Int) { Direction = ParameterDirection.Output };
        await db.Database.ExecuteSqlRawAsync(LockSql, [resource, result], cancellationToken);

        return IsGranted(result.Value);
    }

    public async Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            // The row version no longer matches: someone changed the listing since it was read. No database text is carried on.
            throw new ListingConcurrencyException();
        }
    }

    /// <summary>The lock name of a user: a fixed prefix and the canonical text of the (already validated) GUID.</summary>
    internal static string LockResource(Guid userId) => LockResourcePrefix + userId.ToString("D");

    /// <summary>0 and 1 grant the lock; a negative code is a timeout, a cancelled request, a deadlock victim or an error.</summary>
    internal static bool IsGranted(object? code) => code is int value && value >= 0;
}
