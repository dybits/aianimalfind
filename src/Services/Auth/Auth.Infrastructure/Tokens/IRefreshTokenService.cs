namespace Auth.Infrastructure.Tokens;

/// <summary>Issues, rotates and revokes refresh tokens (ADR-0005).</summary>
public interface IRefreshTokenService
{
    /// <summary>
    /// Starts a new session for a login and returns its first token. Also cleans up and caps the user's sessions. The session
    /// is bound to <paramref name="securityStamp"/>, the stamp of the account as the caller read it; if the stamp changes
    /// afterwards (a Google link, a role revoke) the session can never be rotated (ADR-0010).
    /// </summary>
    Task<IssuedRefreshToken> IssueForNewSessionAsync(Guid userId, string securityStamp, CancellationToken cancellationToken);

    /// <summary>
    /// Exchanges a token for its successor. Presenting a token that was already consumed revokes the whole session.
    /// </summary>
    Task<RefreshResult> RotateAsync(string? token, CancellationToken cancellationToken);

    /// <summary>
    /// Revokes the session of the token, but only if it belongs to <paramref name="userId"/>. Returns
    /// <see langword="true"/> when a session was revoked; unknown, malformed, foreign or already revoked tokens are no-ops.
    /// </summary>
    Task<bool> RevokeAsync(string? token, Guid userId, CancellationToken cancellationToken);
}
