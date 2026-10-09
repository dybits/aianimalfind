using Auth.Infrastructure.Audit;
using Microsoft.Extensions.Options;

namespace Auth.Infrastructure.Tokens;

/// <summary>
/// The refresh-token rules: one session per login, opaque 256-bit tokens stored as SHA-256 hashes, single-use rotation
/// inside one transaction, reuse of a consumed token revokes the whole session, 14-day absolute expiry, at most
/// <see cref="RefreshTokenOptions.MaxActiveSessionsPerUser"/> active sessions per user.
/// </summary>
public sealed class RefreshTokenService(
    IRefreshSessionRepository repository,
    IRefreshTokenGenerator generator,
    IOptions<RefreshTokenOptions> options,
    TimeProvider timeProvider,
    AuthAudit audit) : IRefreshTokenService
{
    /// <summary>Sessions that expired longer ago than this are deleted at login (no background job, ADR-0003).</summary>
    internal static readonly TimeSpan ExpiredSessionRetention = TimeSpan.FromDays(1);

    public async Task<IssuedRefreshToken> IssueForNewSessionAsync(Guid userId, string securityStamp, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(securityStamp);

        IssuedRefreshToken? issued = null;
        var stampHash = SecurityStampHasher.Hash(securityStamp);

        await repository.ExecuteInTransactionAsync(async operationToken =>
        {
            var now = timeProvider.GetUtcNow();
            var settings = options.Value;

            await repository.DeleteExpiredSessionsAsync(userId, now - ExpiredSessionRetention, operationToken);
            await RevokeOldestBeyondTheCapAsync(userId, now, settings.MaxActiveSessionsPerUser, operationToken);

            var value = generator.Generate();
            var hash = RefreshTokenHasher.HashToken(value);
            var session = new RefreshSession
            {
                UserId = userId,
                CreatedAt = now,
                ExpiresAt = now + settings.Lifetime,
                StampHash = stampHash,
            };
            var token = new RefreshToken { TokenHash = hash, CreatedAt = now };

            await repository.AddSessionWithTokenAsync(session, token, operationToken);
            issued = new IssuedRefreshToken(value, session.ExpiresAt - now, session.Id);
        }, cancellationToken);

        return issued ?? throw new InvalidOperationException("The refresh session was not created.");
    }

    public async Task<RefreshResult> RotateAsync(string? token, CancellationToken cancellationToken)
    {
        if (!RefreshTokenHasher.TryHash(token, out var hash))
        {
            return RefreshResult.Rejected(RefreshRejectionReason.Malformed);
        }

        var result = RefreshResult.Rejected(RefreshRejectionReason.NotFound);
        var attempts = 0;
        (Guid UserId, Guid SessionId)? reuse = null;

        await repository.ExecuteInTransactionAsync(async operationToken =>
        {
            attempts++;
            reuse = null;
            var now = timeProvider.GetUtcNow();

            var stored = await repository.FindTokenWithSessionAsync(hash, operationToken);
            if (stored is null)
            {
                result = RefreshResult.Rejected(RefreshRejectionReason.NotFound);
                return;
            }

            if (!IsActive(stored.Session, now))
            {
                result = RefreshResult.Rejected(RefreshRejectionReason.RevokedOrExpired);
                return;
            }

            // The session must still belong to the account state it was created under: a changed security stamp (Google
            // link, role revoke) ends it here, before anything is consumed. This also closes the race of a login that read
            // the account just before the change and created its session just after it.
            var currentStamp = await repository.GetSecurityStampAsync(stored.Session.UserId, operationToken);
            if (currentStamp is null)
            {
                result = RefreshResult.Rejected(RefreshRejectionReason.UserNotFound);
                return;
            }

            if (!SecurityStampHasher.Matches(stored.Session.StampHash, currentStamp))
            {
                await repository.RevokeSessionAsync(stored.Session.Id, RevocationReason.SecurityStampChanged, now, operationToken);
                result = RefreshResult.Rejected(RefreshRejectionReason.SecurityStampChanged);
                return;
            }

            // The consume only succeeds for an unconsumed token of a session that is still active, in one statement,
            // so a logout that commits between the read above and this update cannot be overtaken.
            if (!await repository.TryConsumeAsync(stored.Id, now, operationToken))
            {
                var current = await repository.FindTokenWithSessionAsync(hash, operationToken);
                if (current is null)
                {
                    result = RefreshResult.Rejected(RefreshRejectionReason.NotFound);
                    return;
                }

                if (!IsActive(current.Session, now))
                {
                    // Revoked (logout, reuse elsewhere) or expired in the meantime: not theft, nothing to revoke.
                    result = RefreshResult.Rejected(RefreshRejectionReason.RevokedOrExpired);
                    return;
                }

                // A retry after a transient failure may be looking at its own earlier, already committed consume. That is
                // not evidence of theft, so the session is left alone and the caller has to log in again.
                if (current.ConsumedAt is null || attempts > 1)
                {
                    result = RefreshResult.Rejected(RefreshRejectionReason.Indeterminate);
                    return;
                }

                // Consumed earlier, also by a concurrent request: treat as theft and end the whole login chain.
                await repository.RevokeSessionAsync(current.Session.Id, RevocationReason.ReuseDetected, now, operationToken);
                reuse = (current.Session.UserId, current.Session.Id);
                result = RefreshResult.Rejected(RefreshRejectionReason.ReuseDetected);
                return;
            }

            var successorValue = generator.Generate();
            await repository.AddTokenAsync(
                new RefreshToken { SessionId = stored.Session.Id, TokenHash = RefreshTokenHasher.HashToken(successorValue), CreatedAt = now },
                operationToken);

            result = RefreshResult.Success(
                stored.Session.UserId,
                new IssuedRefreshToken(successorValue, stored.Session.ExpiresAt - now, stored.Session.Id));
        }, cancellationToken);

        // Audited once, after the transaction, so a retried operation cannot write the warning twice.
        if (reuse is { } detected)
        {
            audit.RefreshReuseDetected(detected.UserId, detected.SessionId);
        }

        return result;
    }

    private static bool IsActive(RefreshSession session, DateTimeOffset now) =>
        session.RevokedAt is null && session.ExpiresAt > now;

    public async Task<bool> RevokeAsync(string? token, Guid userId, CancellationToken cancellationToken)
    {
        if (!RefreshTokenHasher.TryHash(token, out var hash))
        {
            return false;
        }

        var stored = await repository.FindTokenWithSessionAsync(hash, cancellationToken);
        var session = stored?.Session;

        // Another user's session, an unknown token and an already revoked session are all silent no-ops.
        if (session is null || session.UserId != userId || session.RevokedAt is not null)
        {
            return false;
        }

        await repository.RevokeSessionAsync(session.Id, RevocationReason.Logout, timeProvider.GetUtcNow(), cancellationToken);
        audit.Logout(userId, session.Id);
        return true;
    }

    private async Task RevokeOldestBeyondTheCapAsync(Guid userId, DateTimeOffset now, int maxActiveSessions, CancellationToken cancellationToken)
    {
        // The new session counts too, so at most (max - 1) existing sessions may stay active.
        var active = await repository.GetActiveSessionsAsync(userId, now, cancellationToken);
        var excess = active.Count - (maxActiveSessions - 1);

        foreach (var session in active.Take(Math.Max(0, excess)))
        {
            await repository.RevokeSessionAsync(session.Id, RevocationReason.SessionLimit, now, cancellationToken);
        }
    }
}
