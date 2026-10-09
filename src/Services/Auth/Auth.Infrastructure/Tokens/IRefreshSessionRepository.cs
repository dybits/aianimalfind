namespace Auth.Infrastructure.Tokens;

/// <summary>
/// Persistence port of the refresh-session service. The EF Core implementation holds the SQL; the service holds the
/// rules (rotation, reuse detection, expiry, session cap) and is tested against a mock of this interface.
/// </summary>
public interface IRefreshSessionRepository
{
    /// <summary>Finds a token by the hash of its value, with its session loaded.</summary>
    Task<RefreshToken?> FindTokenWithSessionAsync(byte[] tokenHash, CancellationToken cancellationToken);

    /// <summary>
    /// Atomically marks the token as consumed if it has not been consumed yet and its session is still active (not
    /// revoked, not expired at <paramref name="now"/>). Returns <see langword="false"/> when it was already consumed,
    /// including by a concurrent request, or when the session was revoked in the meantime.
    /// </summary>
    Task<bool> TryConsumeAsync(Guid tokenId, DateTimeOffset now, CancellationToken cancellationToken);

    /// <summary>Revokes a session that is not revoked yet (no-op otherwise).</summary>
    Task RevokeSessionAsync(Guid sessionId, RevocationReason reason, DateTimeOffset now, CancellationToken cancellationToken);

    /// <summary>Stores a new session together with its first token.</summary>
    Task AddSessionWithTokenAsync(RefreshSession session, RefreshToken token, CancellationToken cancellationToken);

    /// <summary>Stores the successor token of a rotation.</summary>
    Task AddTokenAsync(RefreshToken token, CancellationToken cancellationToken);

    /// <summary>Deletes the user's sessions that expired before the given time (their tokens go with them).</summary>
    Task DeleteExpiredSessionsAsync(Guid userId, DateTimeOffset expiredBefore, CancellationToken cancellationToken);

    /// <summary>The user's sessions that are neither revoked nor expired, oldest first.</summary>
    Task<IReadOnlyList<RefreshSession>> GetActiveSessionsAsync(Guid userId, DateTimeOffset now, CancellationToken cancellationToken);

    /// <summary>
    /// The current security stamp of the user, or <see langword="null"/> when the user does not exist (an account without a
    /// stamp reads as the empty string). The rotation compares it with the stamp the session was created under.
    /// </summary>
    Task<string?> GetSecurityStampAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>
    /// Revokes every active session (not revoked, not expired at <paramref name="now"/>) of the user with one statement and
    /// returns how many were revoked. It runs on the caller's context, so inside an open transaction it is part of it.
    /// </summary>
    Task<int> RevokeAllActiveSessionsAsync(Guid userId, RevocationReason reason, DateTimeOffset now, CancellationToken cancellationToken);

    /// <summary>Runs the operation in one database transaction, inside the connection's retry strategy.</summary>
    Task ExecuteInTransactionAsync(Func<CancellationToken, Task> operation, CancellationToken cancellationToken);
}
