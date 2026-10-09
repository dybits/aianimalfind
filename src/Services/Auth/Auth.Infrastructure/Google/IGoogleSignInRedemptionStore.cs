namespace Auth.Infrastructure.Google;

/// <summary>
/// The single-use ledger of Google sign-in proofs (ADR-0009). A proof is redeemed once; presenting it again is a replay.
/// </summary>
public interface IGoogleSignInRedemptionStore
{
    /// <summary>
    /// Records the proof as redeemed. Returns <see langword="true"/> when this call redeemed it and <see langword="false"/>
    /// when it was redeemed before (replay, also by a concurrent request: the primary key decides). Expired rows are deleted
    /// first, a few at a time, so the table stays small without a background job.
    /// </summary>
    /// <param name="nonceHash">SHA-256 of the nonce verifier (32 bytes).</param>
    /// <param name="expiresAt">Until when the row must be kept (see <see cref="GoogleSignInRedemptionPolicy.ExpiresAt"/>).</param>
    /// <param name="cancellationToken">Cancels the database calls.</param>
    Task<bool> TryRedeemAsync(byte[] nonceHash, DateTimeOffset expiresAt, CancellationToken cancellationToken);
}
