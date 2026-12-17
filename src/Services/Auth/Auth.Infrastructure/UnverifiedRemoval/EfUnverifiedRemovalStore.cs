using System.Data;
using Auth.Infrastructure.Identity;
using Auth.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Auth.Infrastructure.UnverifiedRemoval;

/// <summary>
/// <see cref="IUnverifiedRemovalStore"/> over EF Core with plain parameterised SQL. Every statement is a constant, so a unit test can pin it: the lock in
/// the run claim, the predicates that forbid moving a moment earlier, the <c>TOP</c> limits, the order, the key of every update. The candidate filter in the
/// lists repeats the removal rule in SQL only to narrow the rows; the decision is made again in C# and in the delete itself, under the lock.
/// </summary>
internal sealed class EfUnverifiedRemovalStore(AuthDbContext db) : IUnverifiedRemovalStore
{
    internal const string ClockSql = "SELECT SYSUTCDATETIME() AS [Value]";

    internal const string LockRunStateSql = "SELECT [LastRunAt], [NextRunAt] FROM [auth].[UnverifiedRemovalState] WITH (UPDLOCK, ROWLOCK) WHERE [Id] = 1";

    internal const string SetRunSql = "UPDATE [auth].[UnverifiedRemovalState] SET [LastRunAt] = @last, [NextRunAt] = @next WHERE [Id] = 1";

    internal const string SetNextRunSql = "UPDATE [auth].[UnverifiedRemovalState] SET [NextRunAt] = @next WHERE [Id] = 1";

    /// <summary>Only later: a moment that is earlier than the floor moves to the floor; a later one is not touched.</summary>
    internal const string ShiftMomentsSql = "UPDATE [auth].[Users] SET [RemovalDueAt] = @floor WHERE [RemovalDueAt] IS NOT NULL AND [RemovalDueAt] < @floor";

    internal const string ClearStaffMomentsSql =
        "UPDATE [u] SET [u].[RemovalDueAt] = NULL FROM [auth].[Users] AS [u] WHERE [u].[RemovalDueAt] IS NOT NULL " +
        "AND EXISTS (SELECT 1 FROM [auth].[UserRoles] AS [ur] INNER JOIN [auth].[Roles] AS [r] ON [r].[Id] = [ur].[RoleId] " +
        "WHERE [ur].[UserId] = [u].[Id] AND ([r].[Name] IS NULL OR [r].[Name] <> @userRole))";

    /// <summary>Sets a moment only where none exists and the account is not kept: it can never move an existing moment.</summary>
    internal const string SetMomentSql =
        "UPDATE [auth].[Users] SET [RemovalDueAt] = @moment WHERE [Id] = @id AND [RemovalDueAt] IS NULL AND [RemovalKept] = 0";

    internal const string MarkKeptSql = "UPDATE [auth].[Users] SET [RemovalKept] = 1, [RemovalDueAt] = NULL WHERE [Id] = @id";

    /// <summary>The narrowing of the removal rule in SQL: unconfirmed, a password, not kept, no external login, no role but User.</summary>
    internal const string CandidateFilter =
        "[u].[EmailConfirmed] = 0 AND [u].[PasswordHash] IS NOT NULL AND [u].[RemovalKept] = 0 " +
        "AND NOT EXISTS (SELECT 1 FROM [auth].[UserLogins] AS [l] WHERE [l].[UserId] = [u].[Id]) " +
        "AND NOT EXISTS (SELECT 1 FROM [auth].[UserRoles] AS [ur] INNER JOIN [auth].[Roles] AS [r] ON [r].[Id] = [ur].[RoleId] " +
        "WHERE [ur].[UserId] = [u].[Id] AND ([r].[Name] IS NULL OR [r].[Name] <> @userRole))";

    internal const string ListWithoutMomentSql =
        "SELECT TOP (@take) [u].[Id] AS [Value] FROM [auth].[Users] AS [u] WHERE " + CandidateFilter +
        " AND [u].[RemovalDueAt] IS NULL ORDER BY [u].[CreatedAt], [u].[Id]";

    internal const string CountDueSql =
        "SELECT COUNT(*) AS [Value] FROM [auth].[Users] AS [u] WHERE " + CandidateFilter + " AND [u].[RemovalDueAt] IS NOT NULL AND [u].[RemovalDueAt] <= @now";

    internal const string ListDueSql =
        "SELECT TOP (@take) [u].[Id] AS [Value] FROM [auth].[Users] AS [u] WHERE " + CandidateFilter +
        " AND [u].[RemovalDueAt] IS NOT NULL AND [u].[RemovalDueAt] <= @now ORDER BY [u].[RemovalDueAt], [u].[Id]";

    internal const string FreshLinkSql =
        "SELECT CASE WHEN EXISTS (SELECT 1 FROM [auth].[EmailVerificationTokens] WHERE [UserId] = @id AND [IssuedAt] > @since) THEN 1 ELSE 0 END AS [Value]";

    public async Task<DateTimeOffset> GetDatabaseTimeAsync(CancellationToken cancellationToken)
    {
        var value = await db.Database.SqlQueryRaw<DateTime>(ClockSql).SingleAsync(cancellationToken);
        return new DateTimeOffset(DateTime.SpecifyKind(value, DateTimeKind.Utc));
    }

    public async Task<RunState?> LockRunStateAsync(CancellationToken cancellationToken)
    {
        var rows = await db.Database.SqlQueryRaw<RunStateRow>(LockRunStateSql).ToListAsync(cancellationToken);
        return rows.Count == 1 ? new RunState(rows[0].LastRunAt, rows[0].NextRunAt) : null;
    }

    public Task ShiftMomentsAsync(DateTimeOffset floor, CancellationToken cancellationToken) =>
        db.Database.ExecuteSqlRawAsync(ShiftMomentsSql, [Time("@floor", floor)], cancellationToken);

    public Task ClearStaffMomentsAsync(CancellationToken cancellationToken) =>
        db.Database.ExecuteSqlRawAsync(ClearStaffMomentsSql, [UserRole()], cancellationToken);

    public Task SetRunAsync(DateTimeOffset lastRunAt, DateTimeOffset nextRunAt, CancellationToken cancellationToken) =>
        db.Database.ExecuteSqlRawAsync(SetRunSql, [Time("@last", lastRunAt), Time("@next", nextRunAt)], cancellationToken);

    public Task SetNextRunAsync(DateTimeOffset nextRunAt, CancellationToken cancellationToken) =>
        db.Database.ExecuteSqlRawAsync(SetNextRunSql, [Time("@next", nextRunAt)], cancellationToken);

    public async Task<IReadOnlyList<Guid>> ListWithoutMomentAsync(int take, CancellationToken cancellationToken) =>
        await db.Database.SqlQueryRaw<Guid>(ListWithoutMomentSql, [Take(take), UserRole()]).ToListAsync(cancellationToken);

    public async Task<bool> SetMomentAsync(Guid userId, DateTimeOffset moment, CancellationToken cancellationToken) =>
        await db.Database.ExecuteSqlRawAsync(SetMomentSql, [Id(userId), Time("@moment", moment)], cancellationToken) == 1;

    public Task MarkKeptAsync(Guid userId, CancellationToken cancellationToken) =>
        db.Database.ExecuteSqlRawAsync(MarkKeptSql, [Id(userId)], cancellationToken);

    public async Task<int> CountDueAsync(DateTimeOffset now, CancellationToken cancellationToken) =>
        await db.Database.SqlQueryRaw<int>(CountDueSql, [Time("@now", now), UserRole()]).SingleAsync(cancellationToken);

    public async Task<IReadOnlyList<Guid>> ListDueAsync(DateTimeOffset now, int take, CancellationToken cancellationToken) =>
        await db.Database.SqlQueryRaw<Guid>(ListDueSql, [Take(take), Time("@now", now), UserRole()]).ToListAsync(cancellationToken);

    public async Task<bool> HasFreshLinkAsync(Guid userId, DateTimeOffset since, CancellationToken cancellationToken) =>
        await db.Database.SqlQueryRaw<int>(FreshLinkSql, [Id(userId), Time("@since", since)]).SingleAsync(cancellationToken) == 1;

    private static SqlParameter Id(Guid userId) => new("@id", SqlDbType.UniqueIdentifier) { Value = userId };

    private static SqlParameter Time(string name, DateTimeOffset value) => new(name, SqlDbType.DateTimeOffset) { Value = value };

    private static SqlParameter Take(int take) => new("@take", SqlDbType.Int) { Value = take };

    private static SqlParameter UserRole() => new("@userRole", SqlDbType.NVarChar, 256) { Value = RoleNames.User };
}

/// <summary>The two columns of <see cref="EfUnverifiedRemovalStore.LockRunStateSql"/>.</summary>
internal sealed class RunStateRow
{
    public DateTimeOffset? LastRunAt { get; set; }

    public DateTimeOffset? NextRunAt { get; set; }
}
