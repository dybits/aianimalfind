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

    /// <summary>A Google identity was linked to the account: every session that existed before the proof is revoked (D2).</summary>
    GoogleLinked = 4,

    /// <summary>A role was revoked from the user: every session ends, so the next sign-in carries only the roles held now (ADR-0010, BR-11).</summary>
    RoleRevoked = 5,

    /// <summary>The security stamp changed after the session was created: the session may not be rotated any more (ADR-0010).</summary>
    SecurityStampChanged = 6,
}
