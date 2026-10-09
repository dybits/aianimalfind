using Auth.Infrastructure.Google;

namespace Auth.UnitTests.TestSupport;

/// <summary>
/// An in-memory replay ledger with the observable semantics of the SQL one: a key can be inserted once; expired rows are
/// deleted (at most 100) before an insert. The SQL itself is verified manually (Session GA step GA4).
/// </summary>
internal sealed class InMemoryGoogleSignInRedemptionStore(TimeProvider timeProvider) : IGoogleSignInRedemptionStore
{
    private readonly Dictionary<string, DateTimeOffset> _rows = [];
    private readonly object _gate = new();

    /// <summary>The number of rows currently kept.</summary>
    public int Count
    {
        get
        {
            lock (_gate)
            {
                return _rows.Count;
            }
        }
    }

    public Task<bool> TryRedeemAsync(byte[] nonceHash, DateTimeOffset expiresAt, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        lock (_gate)
        {
            foreach (var expired in _rows.Where(pair => pair.Value < now - GoogleSignInRedemptionStore.CleanupGrace).Take(GoogleSignInRedemptionStore.MaxCleanupRows).Select(pair => pair.Key).ToList())
            {
                _rows.Remove(expired);
            }

            return Task.FromResult(_rows.TryAdd(Convert.ToHexString(nonceHash), expiresAt));
        }
    }
}
