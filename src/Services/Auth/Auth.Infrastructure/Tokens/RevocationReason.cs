namespace Auth.Infrastructure.Tokens;

/// <summary>Why a refresh session was revoked (stored as a tinyint).</summary>
public enum RevocationReason : byte
{
    /// <summary>The user logged out.</summary>
    Logout = 1,

    /// <summary>A consumed token was presented again: suspected theft.</summary>
    ReuseDetected = 2,

    /// <summary>The user has too many active sessions; the oldest is revoked.</summary>
    SessionLimit = 3,
}
