using System.Data;
using Auth.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Auth.Infrastructure.Identity;

/// <summary>
/// SQL Server implementation: one conditional <c>UPDATE</c> per step, so concurrent requests are serialised by the row lock
/// and each sees the result of the others. The statements are parameterised and contain no user input.
/// </summary>
internal sealed class EfLoginAttemptGate(AuthDbContext db, IOptions<IdentityOptions> identity) : ILoginAttemptGate
{
    private const string Table = "[" + AuthDbContext.Schema + "].[Users]";

    // Both statements also change the ConcurrencyStamp, like every Identity update does: a stale Identity UpdateAsync (a copy
    // loaded before the statement) then fails with a concurrency error instead of silently writing its old lock fields back.
    // A retried reserve (connection lost after the commit) may spend two attempts; that only makes the lockout stricter.
    // The attempt that reaches the maximum sets the lock and resets the count in the same statement (like Identity does).
    // deleted.AccessFailedCount tells how many attempts were used before this one.
    private const string ReserveSql =
        "UPDATE " + Table + " " +
        "SET [AccessFailedCount] = CASE WHEN [AccessFailedCount] + 1 >= @max THEN 0 ELSE [AccessFailedCount] + 1 END, " +
        "    [LockoutEnd] = CASE WHEN [AccessFailedCount] + 1 >= @max THEN @lockoutEnd ELSE [LockoutEnd] END, " +
        "    [ConcurrencyStamp] = CONVERT(nvarchar(36), NEWID()) " +
        "OUTPUT deleted.[AccessFailedCount] " +
        "WHERE [Id] = @id AND ([LockoutEnd] IS NULL OR [LockoutEnd] <= @now)";

    // Only the attempt that set the lock (identified by its exact lockout end) may remove it again.
    private const string ClearSql =
        "UPDATE " + Table + " " +
        "SET [AccessFailedCount] = 0, " +
        "    [LockoutEnd] = CASE WHEN @ours IS NOT NULL AND [LockoutEnd] = @ours THEN NULL ELSE [LockoutEnd] END, " +
        "    [ConcurrencyStamp] = CONVERT(nvarchar(36), NEWID()) " +
        "WHERE [Id] = @id AND ([LockoutEnd] IS NULL OR [LockoutEnd] <= @now OR (@ours IS NOT NULL AND [LockoutEnd] = @ours))";

    public Task<AttemptReservation> TryReserveAsync(Guid userId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var lockout = identity.Value.Lockout;
        var lockoutEnd = now + lockout.DefaultLockoutTimeSpan;
        var max = lockout.MaxFailedAccessAttempts;

        return RunAsync(
            async (command, token) =>
            {
                command.CommandText = ReserveSql;
                command.Parameters.Add(new SqlParameter("@id", SqlDbType.UniqueIdentifier) { Value = userId });
                command.Parameters.Add(new SqlParameter("@now", SqlDbType.DateTimeOffset) { Value = now });
                command.Parameters.Add(new SqlParameter("@lockoutEnd", SqlDbType.DateTimeOffset) { Value = lockoutEnd });
                command.Parameters.Add(new SqlParameter("@max", SqlDbType.Int) { Value = max });

                await using var reader = await command.ExecuteReaderAsync(token);
                if (!await reader.ReadAsync(token))
                {
                    return AttemptReservation.Refused(userId);
                }

                var usedBefore = reader.GetInt32(0);
                var locks = usedBefore + 1 >= max;
                return new AttemptReservation(userId, true, locks, locks ? lockoutEnd : null);
            },
            cancellationToken);
    }

    public Task<bool> TryClearAsync(AttemptReservation reservation, DateTimeOffset now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(reservation);

        return RunAsync(
            async (command, token) =>
            {
                command.CommandText = ClearSql;
                command.Parameters.Add(new SqlParameter("@id", SqlDbType.UniqueIdentifier) { Value = reservation.UserId });
                command.Parameters.Add(new SqlParameter("@now", SqlDbType.DateTimeOffset) { Value = now });
                command.Parameters.Add(new SqlParameter("@ours", SqlDbType.DateTimeOffset) { Value = (object?)reservation.LockoutEnd ?? DBNull.Value });

                return await command.ExecuteNonQueryAsync(token) == 1;
            },
            cancellationToken);
    }

    private Task<T> RunAsync<T>(Func<SqlCommand, CancellationToken, Task<T>> execute, CancellationToken cancellationToken)
    {
        var strategy = db.Database.CreateExecutionStrategy();

        return strategy.ExecuteAsync(async attemptToken =>
        {
            await db.Database.OpenConnectionAsync(attemptToken);
            try
            {
                await using var command = ((SqlConnection)db.Database.GetDbConnection()).CreateCommand();
                return await execute(command, attemptToken);
            }
            finally
            {
                await db.Database.CloseConnectionAsync();
            }
        }, cancellationToken);
    }
}

internal sealed class EfUserEntryDetacher(AuthDbContext db) : IUserEntryDetacher
{
    public void Detach(AppUser user)
    {
        ArgumentNullException.ThrowIfNull(user);
        db.Entry(user).State = EntityState.Detached;
    }
}
