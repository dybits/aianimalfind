using Auth.Infrastructure.Google;
using Microsoft.IdentityModel.Tokens;

namespace Auth.UnitTests.TestSupport;

/// <summary>
/// A <see cref="IGoogleSigningKeySource"/> without any HTTP: it serves the keys a test hands it, counts the calls and can
/// simulate a key rotation (<see cref="AfterRefresh"/>) or an outage (<see cref="Failure"/>).
/// </summary>
internal sealed class FakeGoogleSigningKeySource : IGoogleSigningKeySource
{
    public FakeGoogleSigningKeySource(params SecurityKey[] keys)
    {
        Keys = keys.Length == 0 ? [TestGoogleTokens.GoogleKey] : [.. keys];
    }

    /// <summary>The keys served now.</summary>
    public List<SecurityKey> Keys { get; }

    /// <summary>When set, <see cref="GetKeysAsync"/> throws it (Google unreachable, nothing cached).</summary>
    public Exception? Failure { get; set; }

    /// <summary>Runs on <see cref="RefreshKeysAsync"/>: swap <see cref="Keys"/> or <see cref="Failure"/> to simulate Google's answer.</summary>
    public Action? AfterRefresh { get; set; }

    public int GetKeysCalls { get; private set; }

    public int RefreshRequests { get; private set; }

    public Task<IReadOnlyCollection<SecurityKey>> GetKeysAsync(CancellationToken cancellationToken)
    {
        GetKeysCalls++;
        if (Failure is not null)
        {
            throw Failure;
        }

        return Task.FromResult<IReadOnlyCollection<SecurityKey>>([.. Keys]);
    }

    public Task<IReadOnlyCollection<SecurityKey>> RefreshKeysAsync(CancellationToken cancellationToken)
    {
        RefreshRequests++;
        AfterRefresh?.Invoke();
        if (Failure is not null)
        {
            throw Failure;
        }

        return Task.FromResult<IReadOnlyCollection<SecurityKey>>([.. Keys]);
    }
}
