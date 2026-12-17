using Auth.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Auth.Infrastructure.EmailVerification;

/// <summary>
/// EF Core implementation of <see cref="IEmailVerificationStore"/>. The locking hints, the conditional updates and the unique index are verified by
/// the manual session; the shape of the queries is pinned without a database. The hash is only ever a parameter, never part of the SQL text.
/// </summary>
internal sealed class EfEmailVerificationStore(AuthDbContext db) : IEmailVerificationStore
{
    public async Task<VerificationAccount?> LockAccountAsync(Guid userId, CancellationToken cancellationToken) =>
        await LockedAccount(userId).FirstOrDefaultAsync(cancellationToken);

    public async Task<VerificationHistory> GetHistoryAsync(Guid userId, DateTimeOffset windowStart, DateTimeOffset dayStart, CancellationToken cancellationToken)
    {
        var last = await db.EmailVerificationTokens
            .AsNoTracking()
            .Where(token => token.UserId == userId)
            .MaxAsync(token => (DateTimeOffset?)token.IssuedAt, cancellationToken);

        // One query for the 24 hours (at most MaxPerDay rows); the hour is a subset of it.
        var inDay = await IssuedInWindow(userId, dayStart).ToListAsync(cancellationToken);
        var inWindow = inDay.Where(issued => issued > windowStart).ToList();

        return new VerificationHistory(
            last,
            inWindow.Count,
            inWindow.Count == 0 ? null : inWindow[0],
            inDay.Count,
            inDay.Count == 0 ? null : inDay[0]);
    }

    public async Task<Guid> IssueAsync(
        Guid userId, byte[] tokenHash, DateTimeOffset now, DateTimeOffset expiresAt, DateTimeOffset trimBefore, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(tokenHash);

        await db.EmailVerificationTokens
            .Where(token => token.UserId == userId && token.IssuedAt < trimBefore)
            .ExecuteDeleteAsync(cancellationToken);

        await OpenLinks(userId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(token => token.SupersededAt, (DateTimeOffset?)now), cancellationToken);

        var row = new EmailVerificationToken
        {
            UserId = userId,
            TokenHash = tokenHash,
            IssuedAt = now,
            ExpiresAt = expiresAt,
        };
        db.EmailVerificationTokens.Add(row);
        await db.SaveChangesAsync(cancellationToken);

        return row.Id;
    }

    public async Task<VerificationLink?> FindLinkAsync(byte[] tokenHash, CancellationToken cancellationToken) =>
        await LockedLink(tokenHash).FirstOrDefaultAsync(cancellationToken);

    public async Task<bool> ConsumeAsync(Guid linkId, DateTimeOffset now, CancellationToken cancellationToken) =>
        await db.EmailVerificationTokens
            .Where(token => token.Id == linkId && token.ConsumedAt == null && token.SupersededAt == null)
            .ExecuteUpdateAsync(setters => setters.SetProperty(token => token.ConsumedAt, (DateTimeOffset?)now), cancellationToken) == 1;

    /// <summary>The user row with an update lock (the lock lives until the surrounding transaction ends), projected to what the decision needs.</summary>
    internal IQueryable<VerificationAccount> LockedAccount(Guid userId) =>
        db.Users
            .FromSql($"SELECT * FROM [auth].[Users] WITH (UPDLOCK, ROWLOCK) WHERE [Id] = {userId}")
            .AsNoTracking()
            .Select(user => new VerificationAccount(user.Email, user.EmailConfirmed, user.RemovalDueAt));

    /// <summary>The link row with an update lock, found by the hash of its token.</summary>
    internal IQueryable<VerificationLink> LockedLink(byte[] tokenHash) =>
        db.EmailVerificationTokens
            .FromSql($"SELECT * FROM [auth].[EmailVerificationTokens] WITH (UPDLOCK, ROWLOCK) WHERE [TokenHash] = {tokenHash}")
            .AsNoTracking()
            .Select(token => new VerificationLink(token.Id, token.UserId, token.ExpiresAt, token.ConsumedAt, token.SupersededAt));

    /// <summary>The issue times inside a rolling window, oldest first (served by <c>IX_EmailVerificationTokens_UserId_IssuedAt</c>).</summary>
    internal IQueryable<DateTimeOffset> IssuedInWindow(Guid userId, DateTimeOffset windowStart) =>
        db.EmailVerificationTokens
            .AsNoTracking()
            .Where(token => token.UserId == userId && token.IssuedAt > windowStart)
            .OrderBy(token => token.IssuedAt)
            .Select(token => token.IssuedAt);

    /// <summary>The links of a user that are neither used nor replaced.</summary>
    internal IQueryable<EmailVerificationToken> OpenLinks(Guid userId) =>
        db.EmailVerificationTokens.Where(token => token.UserId == userId && token.ConsumedAt == null && token.SupersededAt == null);
}
