namespace Auth.Infrastructure.Tokens;

/// <summary>
/// One refresh token of a session. Only the SHA-256 hash of the 256-bit random value is stored, so a database leak
/// does not reveal usable tokens. A token is single use: rotation sets <see cref="ConsumedAt"/>.
/// </summary>
public sealed class RefreshToken
{
    /// <summary>EF Core sequential GUID.</summary>
    public Guid Id { get; set; }

    public Guid SessionId { get; set; }

    public RefreshSession Session { get; set; } = null!;

#pragma warning disable CA1819 // EF Core maps a binary column to byte[].
    /// <summary>SHA-256 of the token value (32 bytes, unique).</summary>
    public byte[] TokenHash { get; set; } = [];
#pragma warning restore CA1819

    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>Set when the token was exchanged; presenting a consumed token again means theft.</summary>
    public DateTimeOffset? ConsumedAt { get; set; }
}
