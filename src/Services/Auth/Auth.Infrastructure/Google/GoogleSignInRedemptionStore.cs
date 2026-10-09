using Auth.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Auth.Infrastructure.Google;

/// <summary>The two database operations of the ledger. The EF implementation holds the SQL (verified manually, check M25).</summary>
public interface IGoogleSignInRedemptionLedger
{
    /// <summary>Deletes at most <paramref name="maxRows"/> rows whose expiry lies before <paramref name="expiredBefore"/>.</summary>
    Task DeleteExpiredAsync(DateTimeOffset expiredBefore, int maxRows, CancellationToken cancellationToken);

    /// <summary>Inserts the row. A duplicate key surfaces as a <see cref="DbUpdateException"/> for the unique-constraint detector.</summary>
    Task InsertAsync(GoogleSignInRedemption redemption, CancellationToken cancellationToken);
}

/// <summary>
/// The rules of the replay ledger over <see cref="IGoogleSignInRedemptionLedger"/>: cleanup first, then the insert, and a unique
/// violation means "already redeemed". A retried insert after an ambiguous commit also reads as a replay: the client simply
/// signs in again with a fresh nonce.
/// </summary>
public sealed class GoogleSignInRedemptionStore(
    IGoogleSignInRedemptionLedger ledger,
    IUniqueConstraintDetector uniqueConstraints,
    TimeProvider timeProvider) : IGoogleSignInRedemptionStore
{
    /// <summary>The most rows one redemption deletes (keeps the statement short; no job, no timer).</summary>
    public const int MaxCleanupRows = 100;

    /// <summary>
    /// How long past its expiry a row is kept. A proof is accepted while <c>now &lt;= ExpiresAt</c>, but the cleanup of a later
    /// request has its own, later "now" (and another instance may have a drifting clock): deleting at exactly <c>ExpiresAt</c>
    /// could remove the row of a proof that was validated a moment ago and let its replay insert again. The grace closes that gap.
    /// </summary>
    public static readonly TimeSpan CleanupGrace = TimeSpan.FromMinutes(1);

    public async Task<bool> TryRedeemAsync(byte[] nonceHash, DateTimeOffset expiresAt, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(nonceHash);
        if (nonceHash.Length != GoogleSignInRedemptionPolicy.NonceHashLength)
        {
            throw new ArgumentException("The nonce hash must be a SHA-256 hash (32 bytes).", nameof(nonceHash));
        }

        var now = timeProvider.GetUtcNow();
        await ledger.DeleteExpiredAsync(now - CleanupGrace, MaxCleanupRows, cancellationToken);

        try
        {
            await ledger.InsertAsync(
                new GoogleSignInRedemption { Nonce = nonceHash, RedeemedAt = now, ExpiresAt = expiresAt },
                cancellationToken);
            return true;
        }
        catch (DbUpdateException exception) when (uniqueConstraints.IsUniqueViolation(exception))
        {
            return false;
        }
    }
}

/// <summary>EF Core implementation of the ledger: one parameterised <c>DELETE TOP</c> and one insert on the scoped context.</summary>
internal sealed class EfGoogleSignInRedemptionLedger(AuthDbContext db) : IGoogleSignInRedemptionLedger
{
    public async Task DeleteExpiredAsync(DateTimeOffset expiredBefore, int maxRows, CancellationToken cancellationToken)
    {
        // EF Core cannot limit ExecuteDelete; the interpolated values are sent as SQL parameters, never concatenated.
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"DELETE TOP ({maxRows}) FROM [auth].[GoogleSignInRedemptions] WHERE [ExpiresAt] < {expiredBefore}",
            cancellationToken);
    }

    public async Task InsertAsync(GoogleSignInRedemption redemption, CancellationToken cancellationToken)
    {
        var entry = db.Set<GoogleSignInRedemption>().Add(redemption);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            // The failed row must not be saved again by a later save on this scoped context.
            entry.State = EntityState.Detached;
            throw;
        }
    }
}
