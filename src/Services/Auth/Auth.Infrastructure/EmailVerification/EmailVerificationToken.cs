namespace Auth.Infrastructure.EmailVerification;

/// <summary>
/// One e-mail verification link of an account (FEAT-013, ADR-0025). Only the SHA-256 hash of the 256-bit random token is stored, so a database
/// leak does not reveal usable links. No address and no token text is kept; the row is removed with the account (foreign key cascade). A link is single
/// use (<see cref="ConsumedAt"/>) and a newer link supersedes older ones (<see cref="SupersededAt"/>).
/// </summary>
internal sealed class EmailVerificationToken
{
    /// <summary>EF Core sequential GUID; also the message id of the mail.</summary>
    public Guid Id { get; set; }

    /// <summary>The account the link verifies.</summary>
    public Guid UserId { get; set; }

#pragma warning disable CA1819 // EF Core maps a binary column to byte[].
    /// <summary>SHA-256 of the token (32 bytes, unique). Never log it.</summary>
    public byte[] TokenHash { get; set; } = [];
#pragma warning restore CA1819

    /// <summary>When the link was issued (also drives the resend cooldown and the hourly count).</summary>
    public DateTimeOffset IssuedAt { get; set; }

    /// <summary>When the link stops working (<see cref="IssuedAt"/> plus the link lifetime).</summary>
    public DateTimeOffset ExpiresAt { get; set; }

    /// <summary>Set when the link was used. <see langword="null"/> while unused.</summary>
    public DateTimeOffset? ConsumedAt { get; set; }

    /// <summary>Set when a newer link replaced this one. <see langword="null"/> while it is the newest.</summary>
    public DateTimeOffset? SupersededAt { get; set; }
}
