using Auth.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Auth.Infrastructure.Tokens;

internal sealed class EfRefreshSessionRepository(AuthDbContext db) : IRefreshSessionRepository
{
    public Task<RefreshToken?> FindTokenWithSessionAsync(byte[] tokenHash, CancellationToken cancellationToken) =>
        db.RefreshTokens
            .AsNoTracking()
            .Include(token => token.Session)
            .SingleOrDefaultAsync(token => token.TokenHash == tokenHash, cancellationToken);

    public async Task<bool> TryConsumeAsync(Guid tokenId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        // One conditional UPDATE: of two concurrent exchanges of the same token exactly one sees 1 affected row. The
        // session must still be active in the same statement, so a refresh racing a logout cannot win.
        var affected = await db.RefreshTokens
            .Where(token => token.Id == tokenId
                && token.ConsumedAt == null
                && token.Session.RevokedAt == null
                && token.Session.ExpiresAt > now)
            .ExecuteUpdateAsync(setters => setters.SetProperty(token => token.ConsumedAt, now), cancellationToken);

        return affected == 1;
    }

    public Task RevokeSessionAsync(Guid sessionId, RevocationReason reason, DateTimeOffset now, CancellationToken cancellationToken) =>
        db.RefreshSessions
            .Where(session => session.Id == sessionId && session.RevokedAt == null)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(session => session.RevokedAt, now)
                    .SetProperty(session => session.RevocationReason, (RevocationReason?)reason),
                cancellationToken);

    public Task<string?> GetSecurityStampAsync(Guid userId, CancellationToken cancellationToken) =>
        db.Users
            .AsNoTracking()
            .Where(user => user.Id == userId)
            .Select(user => (string?)(user.SecurityStamp ?? string.Empty))
            .FirstOrDefaultAsync(cancellationToken);

    public Task<int> RevokeAllActiveSessionsAsync(Guid userId, RevocationReason reason, DateTimeOffset now, CancellationToken cancellationToken) =>
        db.RefreshSessions
            .Where(session => session.UserId == userId && session.RevokedAt == null && session.ExpiresAt > now)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(session => session.RevokedAt, now)
                    .SetProperty(session => session.RevocationReason, (RevocationReason?)reason),
                cancellationToken);

    public async Task AddSessionWithTokenAsync(RefreshSession session, RefreshToken token, CancellationToken cancellationToken)
    {
        session.Tokens.Add(token);
        db.RefreshSessions.Add(session);
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task AddTokenAsync(RefreshToken token, CancellationToken cancellationToken)
    {
        db.RefreshTokens.Add(token);
        await db.SaveChangesAsync(cancellationToken);
    }

    public Task DeleteExpiredSessionsAsync(Guid userId, DateTimeOffset expiredBefore, CancellationToken cancellationToken) =>
        db.RefreshSessions
            .Where(session => session.UserId == userId && session.ExpiresAt < expiredBefore)
            .ExecuteDeleteAsync(cancellationToken);

    public async Task<IReadOnlyList<RefreshSession>> GetActiveSessionsAsync(Guid userId, DateTimeOffset now, CancellationToken cancellationToken) =>
        await db.RefreshSessions
            .AsNoTracking()
            .Where(session => session.UserId == userId && session.RevokedAt == null && session.ExpiresAt > now)
            .OrderBy(session => session.CreatedAt)
            .ToListAsync(cancellationToken);

    public Task ExecuteInTransactionAsync(Func<CancellationToken, Task> operation, CancellationToken cancellationToken)
    {
        var strategy = db.Database.CreateExecutionStrategy();

        return strategy.ExecuteAsync(async attemptToken =>
        {
            // A retried attempt must not re-save entities that a failed attempt left behind.
            foreach (var entry in db.ChangeTracker.Entries().Where(entry => entry.Entity is RefreshSession or RefreshToken).ToList())
            {
                entry.State = EntityState.Detached;
            }

            await using IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(attemptToken);
            await operation(attemptToken);
            await transaction.CommitAsync(attemptToken);
        }, cancellationToken);
    }
}
