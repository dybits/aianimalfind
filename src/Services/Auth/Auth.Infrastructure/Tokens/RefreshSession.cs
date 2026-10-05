namespace Auth.Infrastructure.Tokens;

/// <summary>
/// One login (the "chain" of refresh tokens it rotates through). Session-level facts live here: the owner, the absolute
/// expiry (login + 14 days, never extended) and the revocation. Revoking a chain is one update of this row.
/// </summary>
public sealed class RefreshSession
{
    /// <summary>EF Core sequential GUID.</summary>
    public Guid Id { get; set; }

    /// <summary>The owner. The row is deleted with the user.</summary>
    public Guid UserId { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>Absolute expiry; rotation does not extend it.</summary>
    public DateTimeOffset ExpiresAt { get; set; }

    /// <summary>When the session was revoked; <see langword="null"/> while it is usable.</summary>
    public DateTimeOffset? RevokedAt { get; set; }

    public RevocationReason? RevocationReason { get; set; }

    /// <summary>Every token the session has issued, consumed or not.</summary>
    public ICollection<RefreshToken> Tokens { get; } = [];
}
