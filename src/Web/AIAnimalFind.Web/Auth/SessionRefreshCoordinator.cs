using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;

namespace AIAnimalFind.Web.Auth;

/// <summary>Refreshes a session's token pair, at most one call per session at a time (BR-4).</summary>
internal interface ISessionRefreshCoordinator
{
    /// <summary>
    /// Exchanges <paramref name="refreshToken"/> for a new pair, or returns the result of the exchange that another request of
    /// the same session already made.
    /// </summary>
    /// <param name="sessionId">The <c>sid</c> of the session (coordination key).</param>
    /// <param name="refreshToken">The refresh token in the caller's cookie.</param>
    /// <param name="cancellationToken">Cancels only the waiting of this caller, never the shared refresh.</param>
    Task<SessionRefreshResult> RefreshAsync(string sessionId, string refreshToken, CancellationToken cancellationToken);
}

/// <summary>
/// Serialises the refresh of one session. Refresh tokens are single use and Auth treats a second use as theft (ADR-0005), so two
/// tabs or parallel requests with the same cookie must never both call Auth. Per session id one request refreshes while the
/// others wait; the result is kept for <c>Session:RefreshResultCacheDuration</c> under the SHA-256 of the consumed refresh token,
/// so a request that still carries the old token gets the new pair instead of causing a reuse. A transient failure is remembered
/// for <c>Session:RefreshFailureBackoff</c>. Singleton; in-process (single Web instance, ADR-0011).
/// </summary>
internal sealed class SessionRefreshCoordinator : ISessionRefreshCoordinator
{
    /// <summary>The most results and back-offs kept; far above any realistic number of sessions on one developer machine.</summary>
    internal const int MaxEntries = 10_000;

    private readonly IAuthApiClient _client;
    private readonly SessionOptions _options;
    private readonly Lock _gatesLock = new();
    private readonly Dictionary<string, Gate> _gates = [];
    private readonly ExpiringStore<string, SessionRefreshResult> _results;
    private readonly ExpiringStore<string, string> _backoffs;

    public SessionRefreshCoordinator(IAuthApiClient client, IOptions<SessionOptions> options, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(time);

        _client = client;
        _options = options.Value;
        _results = new ExpiringStore<string, SessionRefreshResult>(time, MaxEntries);
        _backoffs = new ExpiringStore<string, string>(time, MaxEntries);
    }

    /// <summary>The number of per-session locks currently in use (for tests: it returns to zero when all calls are done).</summary>
    internal int ActiveGateCount
    {
        get
        {
            lock (_gatesLock)
            {
                return _gates.Count;
            }
        }
    }

    public async Task<SessionRefreshResult> RefreshAsync(string sessionId, string refreshToken, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(sessionId);
        ArgumentException.ThrowIfNullOrEmpty(refreshToken);

        var tokenKey = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(refreshToken)));

        if (_results.TryGet(tokenKey, out var cached))
        {
            return cached;
        }

        var gate = Enter(sessionId);
        try
        {
            await gate.Semaphore.WaitAsync(cancellationToken);
            try
            {
                // Another request of this session may have refreshed, or failed, while this one waited.
                if (_results.TryGet(tokenKey, out cached))
                {
                    return cached;
                }

                if (_backoffs.TryGet(sessionId, out _))
                {
                    return new SessionRefreshResult.Deferred(SessionRefreshResult.DeferredBackoff);
                }

                // Not tied to this request: once the refresh token is sent it is consumed, so the result must be recorded
                // even when this caller goes away. The client's own timeout bounds the call.
                var result = await RefreshCoreAsync(refreshToken, CancellationToken.None);
                Record(sessionId, tokenKey, result);
                return result;
            }
            finally
            {
                gate.Semaphore.Release();
            }
        }
        finally
        {
            Leave(sessionId, gate);
        }
    }

    private async Task<SessionRefreshResult> RefreshCoreAsync(string refreshToken, CancellationToken cancellationToken)
    {
        var refresh = await _client.RefreshAsync(refreshToken, cancellationToken);
        if (!refresh.IsSuccess)
        {
            return refresh.Failure switch
            {
                { Reason: AuthUnavailableReason.InvalidResponse } => new SessionRefreshResult.Ended(SessionRefreshResult.EndedByUnreadableRefresh),
                { IsUnavailable: false, StatusCode: StatusCodes.Status401Unauthorized } => new SessionRefreshResult.Ended(SessionRefreshResult.EndedByRefresh),

                // Auth only answers these to a body it cannot accept, which Web never sends: a session that Auth refuses to
                // refresh for good must not stay signed in on the page until its absolute end (SEC-F4A-06).
                {
                    IsUnavailable: false,
                    StatusCode: StatusCodes.Status400BadRequest or StatusCodes.Status413PayloadTooLarge or StatusCodes.Status415UnsupportedMediaType,
                } => new SessionRefreshResult.Ended(SessionRefreshResult.EndedByRejectedRefresh),
                { IsUnavailable: true } or { StatusCode: StatusCodes.Status429TooManyRequests or >= 500 } => new SessionRefreshResult.Deferred(SessionRefreshResult.DeferredUnavailable),
                _ => new SessionRefreshResult.Deferred(SessionRefreshResult.DeferredRejected),
            };
        }

        var tokens = refresh.Value;
        var me = await _client.MeAsync(tokens.AccessToken, cancellationToken);
        if (me.IsSuccess)
        {
            return new SessionRefreshResult.Refreshed(tokens, me.Value);
        }

        if (!me.Failure.IsUnavailable && me.Failure.StatusCode == StatusCodes.Status401Unauthorized)
        {
            return new SessionRefreshResult.Ended(SessionRefreshResult.EndedByMe);
        }

        // The refresh worked, so the old refresh token is gone: the new pair must be kept (the old claims stay until the next refresh).
        return new SessionRefreshResult.Refreshed(tokens, null);
    }

    private void Record(string sessionId, string tokenKey, SessionRefreshResult result)
    {
        switch (result)
        {
            case SessionRefreshResult.Deferred:
                _backoffs.Set(sessionId, string.Empty, _options.RefreshFailureBackoff);
                break;

            default:
                _results.Set(tokenKey, result, _options.RefreshResultCacheDuration);
                _backoffs.Remove(sessionId);
                break;
        }
    }

    private Gate Enter(string sessionId)
    {
        lock (_gatesLock)
        {
            if (!_gates.TryGetValue(sessionId, out var gate))
            {
                gate = new Gate();
                _gates[sessionId] = gate;
            }

            gate.Users++;
            return gate;
        }
    }

    private void Leave(string sessionId, Gate gate)
    {
        lock (_gatesLock)
        {
            gate.Users--;
            if (gate.Users == 0)
            {
                _gates.Remove(sessionId);
                gate.Semaphore.Dispose();
            }
        }
    }

    private sealed class Gate
    {
        public SemaphoreSlim Semaphore { get; } = new(1, 1);

        public int Users { get; set; }
    }
}
