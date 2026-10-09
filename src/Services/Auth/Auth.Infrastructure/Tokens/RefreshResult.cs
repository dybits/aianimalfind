namespace Auth.Infrastructure.Tokens;

/// <summary>A refresh token value that was just issued. Show it to the client once and never log it.</summary>
/// <param name="Token">The opaque token value (base64url).</param>
/// <param name="ExpiresIn">Time until the session expires (absolute; it shrinks on every rotation).</param>
/// <param name="SessionId">The session (login chain) the token belongs to.</param>
public sealed record IssuedRefreshToken(string Token, TimeSpan ExpiresIn, Guid SessionId);

/// <summary>Why a refresh token was not accepted. For the audit log only; the response is always the same 401.</summary>
public enum RefreshRejectionReason
{
    /// <summary>Null, empty or not a well-formed token; no database call was made.</summary>
    Malformed,

    /// <summary>No such token.</summary>
    NotFound,

    /// <summary>The session is revoked or past its absolute expiry.</summary>
    RevokedOrExpired,

    /// <summary>The token was already consumed: suspected theft, the whole session was revoked.</summary>
    ReuseDetected,

    /// <summary>
    /// The outcome cannot be told after a retried transaction (the token looks consumed, possibly by the attempt that
    /// was retried). The session is left alone; the client has to log in again.
    /// </summary>
    Indeterminate,

    /// <summary>The security stamp of the user changed after the session was created: the session was revoked.</summary>
    SecurityStampChanged,

    /// <summary>The user of the session no longer exists.</summary>
    UserNotFound,
}

/// <summary>The outcome of exchanging a refresh token.</summary>
public sealed record RefreshResult
{
    private RefreshResult()
    {
    }

    public bool Succeeded { get; private init; }

    /// <summary>The owner of the session (only when <see cref="Succeeded"/>).</summary>
    public Guid UserId { get; private init; }

    /// <summary>The successor token (only when <see cref="Succeeded"/>).</summary>
    public IssuedRefreshToken? Token { get; private init; }

    /// <summary>The rejection reason (only when not <see cref="Succeeded"/>).</summary>
    public RefreshRejectionReason? Reason { get; private init; }

    public static RefreshResult Success(Guid userId, IssuedRefreshToken token) =>
        new() { Succeeded = true, UserId = userId, Token = token };

    public static RefreshResult Rejected(RefreshRejectionReason reason) =>
        new() { Succeeded = false, Reason = reason };
}
