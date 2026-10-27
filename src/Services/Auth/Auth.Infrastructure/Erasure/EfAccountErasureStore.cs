using Auth.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Auth.Infrastructure.Erasure;

/// <summary>
/// EF Core implementation of <see cref="IAccountErasureStore"/>. The SQL (the cascades behind the user delete, the primary key
/// violation) is verified by the manual session; the shape of the statements is pinned without a database.
/// </summary>
internal sealed class EfAccountErasureStore(AuthDbContext db, IUniqueConstraintDetector uniqueConstraints) : IAccountErasureStore
{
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

    public Task DeleteUserAsync(Guid userId, CancellationToken cancellationToken) =>
        DeleteUserQuery(userId).ExecuteDeleteAsync(cancellationToken);

    /// <summary>The users to delete: exactly the one row with this id (no tracked entity is loaded).</summary>
    internal IQueryable<Identity.AppUser> DeleteUserQuery(Guid userId) => db.Users.Where(user => user.Id == userId);
}
