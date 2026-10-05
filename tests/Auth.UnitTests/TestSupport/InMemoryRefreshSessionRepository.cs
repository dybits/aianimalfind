using Auth.Infrastructure.Tokens;

namespace Auth.UnitTests.TestSupport;

/// <summary>
/// An in-memory <see cref="IRefreshSessionRepository"/> with the same observable semantics as the EF implementation
/// (conditional consume, revoke-once, cascade of expired sessions). It lets multi-step flows run through the real
/// <see cref="RefreshTokenService"/>; the SQL itself is verified manually.
/// </summary>
internal sealed class InMemoryRefreshSessionRepository : IRefreshSessionRepository
{
    private readonly List<RefreshSession> _sessions = [];
    private readonly List<RefreshToken> _tokens = [];

    public IReadOnlyList<RefreshSession> Sessions => _sessions;

    public IReadOnlyList<RefreshToken> Tokens => _tokens;

    public Task<RefreshToken?> FindTokenWithSessionAsync(byte[] tokenHash, CancellationToken cancellationToken) =>
        Task.FromResult(_tokens.FirstOrDefault(token => token.TokenHash.AsSpan().SequenceEqual(tokenHash)));

    public Task<bool> TryConsumeAsync(Guid tokenId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var token = _tokens.Single(candidate => candidate.Id == tokenId);
        var session = _sessions.Single(candidate => candidate.Id == token.SessionId);
        if (token.ConsumedAt is not null || session.RevokedAt is not null || session.ExpiresAt <= now)
        {
            return Task.FromResult(false);
        }

        token.ConsumedAt = now;
        return Task.FromResult(true);
    }

    public Task RevokeSessionAsync(Guid sessionId, RevocationReason reason, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var session = _sessions.Single(candidate => candidate.Id == sessionId);
        if (session.RevokedAt is null)
        {
            session.RevokedAt = now;
            session.RevocationReason = reason;
        }

        return Task.CompletedTask;
    }

    public Task AddSessionWithTokenAsync(RefreshSession session, RefreshToken token, CancellationToken cancellationToken)
    {
        session.Id = Guid.NewGuid();
        token.Id = Guid.NewGuid();
        token.SessionId = session.Id;
        token.Session = session;
        session.Tokens.Add(token);
        _sessions.Add(session);
        _tokens.Add(token);
        return Task.CompletedTask;
    }

    public Task AddTokenAsync(RefreshToken token, CancellationToken cancellationToken)
    {
        var session = _sessions.Single(candidate => candidate.Id == token.SessionId);
        token.Id = Guid.NewGuid();
        token.Session = session;
        session.Tokens.Add(token);
        _tokens.Add(token);
        return Task.CompletedTask;
    }

    public Task DeleteExpiredSessionsAsync(Guid userId, DateTimeOffset expiredBefore, CancellationToken cancellationToken)
    {
        var expired = _sessions.Where(session => session.UserId == userId && session.ExpiresAt < expiredBefore).ToList();
        foreach (var session in expired)
        {
            _sessions.Remove(session);
            _tokens.RemoveAll(token => token.SessionId == session.Id);
        }

        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<RefreshSession>> GetActiveSessionsAsync(Guid userId, DateTimeOffset now, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<RefreshSession>>(
        [
            .. _sessions
                .Where(session => session.UserId == userId && session.RevokedAt is null && session.ExpiresAt > now)
                .OrderBy(session => session.CreatedAt),
        ]);

    public Task ExecuteInTransactionAsync(Func<CancellationToken, Task> operation, CancellationToken cancellationToken) =>
        operation(cancellationToken);
}
