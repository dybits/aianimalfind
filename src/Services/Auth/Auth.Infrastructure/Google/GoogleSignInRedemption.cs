namespace Auth.Infrastructure.Google;

/// <summary>
/// The single-use ledger of Google sign-in proofs (ADR-0009): one row per redeemed nonce verifier. The primary key makes a
/// second redemption of the same proof fail at database level, also across several instances. Only the SHA-256 of the
/// verifier is stored, never the verifier or the ID token. Expired rows are deleted by the insert path, so the table stays
/// tiny without a job (the serverless database must be allowed to pause).
/// </summary>
public sealed class GoogleSignInRedemption
{
    /// <summary>SHA-256 of the nonce verifier (32 bytes). Primary key.</summary>
    public byte[] Nonce { get; set; } = [];

    /// <summary>When the proof was redeemed (UTC).</summary>
    public DateTimeOffset RedeemedAt { get; set; }

    /// <summary>Until when the row must be kept: the proof cannot be presented successfully after this moment anyway.</summary>
    public DateTimeOffset ExpiresAt { get; set; }
}
