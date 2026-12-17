using System.Data;
using Auth.Infrastructure.DeletionConfirmations;
using Auth.Infrastructure.Identity;
using Auth.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Auth.Infrastructure.Erasure;

/// <summary>
/// EF Core implementation of <see cref="IAccountErasureStore"/>. The SQL (the cascades behind the user delete, the primary key
/// violation) is verified by the manual session; the shape of the statements is pinned without a database.
/// </summary>
internal sealed class EfAccountErasureStore(
    AuthDbContext db,
    IUniqueConstraintDetector uniqueConstraints,
    IOptions<DeletionConfirmationOptions> confirmation) : IAccountErasureStore
{
    /// <summary>
    /// FEAT-040: the facts of the removal rule, read with <c>UPDLOCK, ROWLOCK</c> on the user row (held until the transaction ends). The logins are counted
    /// in the same statement; the flags and the count hold no address and no hash.
    /// </summary>
    internal const string LoadForRemovalSql =
        "SELECT CAST([EmailConfirmed] AS bit) AS [EmailConfirmed], " +
        "CAST(CASE WHEN [PasswordHash] IS NOT NULL THEN 1 ELSE 0 END AS bit) AS [HasPassword], " +
        "CAST([RemovalKept] AS bit) AS [RemovalKept], [RemovalDueAt], " +
        "(SELECT COUNT(*) FROM [auth].[UserLogins] AS [l] WHERE [l].[UserId] = @id) AS [ExternalLogins] " +
        "FROM [auth].[Users] WITH (UPDLOCK, ROWLOCK) WHERE [Id] = @id";

    /// <summary>FEAT-040: the role names of the user.</summary>
    internal const string RolesOfUserSql =
        "SELECT [r].[Name] AS [Value] FROM [auth].[UserRoles] AS [ur] INNER JOIN [auth].[Roles] AS [r] ON [r].[Id] = [ur].[RoleId] WHERE [ur].[UserId] = @id";

    /// <summary>
    /// FEAT-040: the delete of the removal. Every protection is repeated in the statement, so a row that changed in a way the earlier read did not see
    /// is simply not deleted: the address is not confirmed, the account is not kept, has a password, a stored moment that has come, no external
    /// login and no role except User. Keyed by the id: never a delete without a key.
    /// </summary>
    internal const string DeleteUnverifiedUserSql =
        "DELETE FROM [auth].[Users] WHERE [Id] = @id " +
        "AND [EmailConfirmed] = 0 AND [RemovalKept] = 0 AND [PasswordHash] IS NOT NULL " +
        "AND [RemovalDueAt] IS NOT NULL AND [RemovalDueAt] <= @now " +
        "AND NOT EXISTS (SELECT 1 FROM [auth].[UserLogins] AS [l] WHERE [l].[UserId] = @id) " +
        "AND NOT EXISTS (SELECT 1 FROM [auth].[UserRoles] AS [ur] INNER JOIN [auth].[Roles] AS [r] ON [r].[Id] = [ur].[RoleId] " +
        "WHERE [ur].[UserId] = @id AND ([r].[Name] IS NULL OR [r].[Name] <> @userRole))";

    public async Task<RemovalRow?> LoadForRemovalAsync(Guid userId, CancellationToken cancellationToken)
    {
        var read = await db.Database
            .SqlQueryRaw<RemovalReadRow>(LoadForRemovalSql, new SqlParameter("@id", SqlDbType.UniqueIdentifier) { Value = userId })
            .ToListAsync(cancellationToken);
        if (read.Count != 1)
        {
            return null;
        }

        var roleNames = await db.Database
            .SqlQueryRaw<string>(RolesOfUserSql, new SqlParameter("@id", SqlDbType.UniqueIdentifier) { Value = userId })
            .ToListAsync(cancellationToken);

        var row = read[0];
        return new RemovalRow(row.EmailConfirmed, row.HasPassword, row.RemovalKept, row.RemovalDueAt, row.ExternalLogins, roleNames);
    }

    public async Task<bool> TryAddPendingForRemovalAsync(Guid userId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var row = UserErasure.Pending(userId, now, ErasureOrigin.Unverified);
        db.UserErasures.Add(row);

        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateException exception) when (uniqueConstraints.IsUniqueViolation(exception))
        {
            db.Entry(row).State = EntityState.Detached;
            return false;
        }
    }

    public Task<int> DeleteUnverifiedUserAsync(Guid userId, DateTimeOffset now, CancellationToken cancellationToken) =>
        db.Database.ExecuteSqlRawAsync(
            DeleteUnverifiedUserSql,
            [
                new SqlParameter("@id", SqlDbType.UniqueIdentifier) { Value = userId },
                new SqlParameter("@now", SqlDbType.DateTimeOffset) { Value = now },
                new SqlParameter("@userRole", SqlDbType.NVarChar, 256) { Value = RoleNames.User },
            ],
            cancellationToken);

    public Task<bool> ExistsAsync(Guid userId, CancellationToken cancellationToken) =>
        db.UserErasures.AsNoTracking().AnyAsync(erasure => erasure.UserId == userId, cancellationToken);

    public async Task<bool> TryAddPendingAsync(Guid userId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var row = UserErasure.Pending(userId, now);
        db.UserErasures.Add(row);

        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateException exception) when (uniqueConstraints.IsUniqueViolation(exception))
        {
            // The row must not be saved again by a later save in this scope.
            db.Entry(row).State = EntityState.Detached;
            return false;
        }
    }

    public async Task<bool> TryAddConfirmationAsync(Guid userId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        // A projection of two columns, read inside the deletion transaction before the user row is deleted. Nothing is tracked.
        var source = await ConfirmationSourceQuery(userId).SingleOrDefaultAsync(cancellationToken);
        var row = BuildConfirmation(userId, source, now);
        if (row is null)
        {
            return false;
        }

        db.DeletionConfirmations.Add(row);
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }

    /// <summary>
    /// The row to store, or <see langword="null"/> when there is nothing to send to: no user, an address that is not confirmed, empty or longer than
    /// the column. A new random message id; the hard stop is the request time plus <c>DeletionConfirmation:MaxWaitForErasure</c>.
    /// </summary>
    internal DeletionConfirmation? BuildConfirmation(Guid userId, ConfirmationSource? source, DateTimeOffset now)
    {
        var address = source?.Email?.Trim();
        if (source is not { EmailConfirmed: true } || string.IsNullOrEmpty(address) || address.Length > DeletionConfirmation.MaxEmailLength)
        {
            return null;
        }

        return DeletionConfirmation.Waiting(userId, address, Guid.NewGuid(), now + confirmation.Value.MaxWaitForErasure);
    }

    public Task DeleteUserAsync(Guid userId, CancellationToken cancellationToken) =>
        DeleteUserQuery(userId).ExecuteDeleteAsync(cancellationToken);

    /// <summary>The address and its confirmation flag of exactly the one user (a projection; no entity is loaded or tracked).</summary>
    internal IQueryable<ConfirmationSource> ConfirmationSourceQuery(Guid userId) =>
        db.Users.AsNoTracking().Where(user => user.Id == userId).Select(user => new ConfirmationSource(user.Email, user.EmailConfirmed));

    /// <summary>The users to delete: exactly the one row with this id (no tracked entity is loaded).</summary>
    internal IQueryable<Identity.AppUser> DeleteUserQuery(Guid userId) => db.Users.Where(user => user.Id == userId);
}

/// <summary>The two columns read to decide whether a confirmation e-mail is possible. Personal data - never log it.</summary>
internal sealed record ConfirmationSource(string? Email, bool EmailConfirmed);

/// <summary>The columns of <see cref="EfAccountErasureStore.LoadForRemovalSql"/>. Scalars only, no address and no hash.</summary>
internal sealed class RemovalReadRow
{
    public bool EmailConfirmed { get; set; }

    public bool HasPassword { get; set; }

    public bool RemovalKept { get; set; }

    public DateTimeOffset? RemovalDueAt { get; set; }

    public int ExternalLogins { get; set; }
}
