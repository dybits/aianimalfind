using System.Diagnostics.CodeAnalysis;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace Auth.Infrastructure.Google;

/// <summary>The signing keys of Google are unavailable and none are cached. The message carries no detail.</summary>
public sealed class GoogleKeysUnavailableException : InvalidOperationException
{
    public GoogleKeysUnavailableException()
        : base("Google signing keys are unavailable.")
    {
    }
}

/// <summary>
/// Google's signing keys through the OpenID Connect discovery document (ADR-0009). Nothing is fetched at construction. The keys
/// are fetched on first use, kept for <see cref="AutomaticRefreshInterval"/> and replaced only by a successful fetch, so the
/// last good set survives a Google outage. <see cref="RefreshKeysAsync"/> fetches synchronously (the caller awaits the new
/// keys), at most once per <see cref="RefreshInterval"/> however often it is called; while Google cannot be reached no fetch is
/// tried more often than every <see cref="FailureBackoff"/>. The metadata address is a constant over HTTPS; it is never
/// configurable and never taken from a token. Fetches are serialised, so concurrent requests share one.
/// </summary>
public sealed class GoogleSigningKeySource : IGoogleSigningKeySource, IDisposable
{
    /// <summary>Google's OpenID Connect discovery document.</summary>
    public const string MetadataAddress = "https://accounts.google.com/.well-known/openid-configuration";

    /// <summary>The only issuer the metadata may declare.</summary>
    public const string Issuer = "https://accounts.google.com";

    /// <summary>The name of the <see cref="HttpClient"/> that talks to Google.</summary>
    public const string HttpClientName = "google-oidc";

    /// <summary>How long fetched keys are used before they are fetched again (Google rotates keys roughly daily and caches them for hours).</summary>
    public static readonly TimeSpan AutomaticRefreshInterval = TimeSpan.FromHours(6);

    /// <summary>The shortest time between two refreshes asked for by an unknown key id, however often they arrive.</summary>
    public static readonly TimeSpan RefreshInterval = TimeSpan.FromMinutes(5);

    /// <summary>The shortest time between two fetches while the last one failed (no keys yet, or the cached keys are stale).</summary>
    public static readonly TimeSpan FailureBackoff = TimeSpan.FromSeconds(30);

    private readonly IDocumentRetriever _retriever;
    private readonly TimeProvider _timeProvider;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private KeySet? _current;
    private DateTimeOffset? _lastAttempt;
    private bool _lastAttemptFailed;

    /// <summary>Creates the source. Nothing is fetched here.</summary>
    /// <param name="retriever">Fetches the documents; normally a <see cref="GoogleDocumentRetriever"/> (HTTPS, Google hosts only, size limit).</param>
    /// <param name="timeProvider">The clock of the intervals.</param>
    public GoogleSigningKeySource(IDocumentRetriever retriever, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(retriever);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _retriever = retriever;
        _timeProvider = timeProvider;
    }

    /// <summary>Creates the source over the named HTTP client of the factory (timeout and handler are set at registration).</summary>
    [ExcludeFromCodeCoverage(Justification = "Thin wiring of the HTTP client; the behaviour is unit-tested through a stub message handler.")]
    public static GoogleSigningKeySource Create(IHttpClientFactory httpClientFactory, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(httpClientFactory);

        return new GoogleSigningKeySource(new GoogleDocumentRetriever(httpClientFactory.CreateClient(HttpClientName)), timeProvider);
    }

    public async Task<IReadOnlyCollection<SecurityKey>> GetKeysAsync(CancellationToken cancellationToken)
    {
        if (Current(_timeProvider.GetUtcNow()) is { } fresh)
        {
            return fresh;
        }

        await _gate.WaitAsync(cancellationToken);
        try
        {
            var now = _timeProvider.GetUtcNow();
            if (Current(now) is { } refreshedByAnother)
            {
                return refreshedByAnother;
            }

            // Empty or stale. After a failed fetch wait out the backoff before trying again.
            if (_lastAttemptFailed && now - _lastAttempt < FailureBackoff)
            {
                return _current?.Keys ?? throw new GoogleKeysUnavailableException();
            }

            return await FetchAsync(cancellationToken);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<IReadOnlyCollection<SecurityKey>> RefreshKeysAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var now = _timeProvider.GetUtcNow();

            // One fetch per interval, however many unknown key ids arrive; a failed fetch also waits out its backoff.
            var interval = _lastAttemptFailed ? FailureBackoff : RefreshInterval;
            if (_lastAttempt is { } last && now - last < interval)
            {
                return _current?.Keys ?? throw new GoogleKeysUnavailableException();
            }

            return await FetchAsync(cancellationToken);
        }
        finally
        {
            _gate.Release();
        }
    }

    public void Dispose() => _gate.Dispose();

    private IReadOnlyCollection<SecurityKey>? Current(DateTimeOffset now) =>
        Volatile.Read(ref _current) is { } set && now - set.FetchedAt < AutomaticRefreshInterval ? set.Keys : null;

    /// <summary>Must be called inside the gate. Keeps the last good keys when the fetch fails; never keeps a partial result.</summary>
#pragma warning disable CA1031 // By design: any failure of the fetch keeps the last good keys; the cause is not interesting to the caller.
    private async Task<IReadOnlyCollection<SecurityKey>> FetchAsync(CancellationToken cancellationToken)
    {
        var previousAttempt = _lastAttempt;
        var attemptedAt = _timeProvider.GetUtcNow();
        _lastAttempt = attemptedAt;
        try
        {
            var configuration = await OpenIdConnectConfigurationRetriever.GetAsync(MetadataAddress, _retriever, cancellationToken);

            // Pin what the metadata says: a deviating issuer or key address is not Google. The retriever has already refused to
            // fetch a key address outside Google's host; this also rejects a deviating issuer. The last good keys stay.
            if (!string.Equals(configuration.Issuer, Issuer, StringComparison.Ordinal)
                || !GoogleDocumentRetriever.IsAllowed(configuration.JwksUri ?? string.Empty))
            {
                throw new GoogleKeysUnavailableException();
            }

            IReadOnlyCollection<SecurityKey> keys = [.. configuration.SigningKeys];
            if (keys.Count == 0)
            {
                throw new GoogleKeysUnavailableException();
            }

            Volatile.Write(ref _current, new KeySet(keys, attemptedAt));
            _lastAttemptFailed = false;
            return keys;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // The caller gave up: nothing was learned about Google, so the attempt does not count.
            _lastAttempt = previousAttempt;
            throw;
        }
        catch (Exception)
        {
            _lastAttemptFailed = true;
            if (_current is { } lastGood)
            {
                return lastGood.Keys;
            }

            throw;
        }
    }
#pragma warning restore CA1031

    /// <summary>An immutable set of keys and when it was fetched (swapped as one object).</summary>
    private sealed record KeySet(IReadOnlyCollection<SecurityKey> Keys, DateTimeOffset FetchedAt);
}
