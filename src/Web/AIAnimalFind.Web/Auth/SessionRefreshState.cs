namespace AIAnimalFind.Web.Auth;

/// <summary>
/// The process-wide state of session refreshes: per-session gates, the result cache and the failure back-off. Singleton and
/// in-process (single Web instance, ADR-0011). It holds no client and does no I/O, so the scoped
/// <see cref="SessionRefreshCoordinator"/> (which owns the request's typed HTTP client) can share it between requests: one refresh
/// per session (BR-4 of FEAT-004). Never register it scoped, or parallel requests would both refresh and Auth would revoke the session.
/// </summary>
internal sealed class SessionRefreshState
{
    /// <summary>The most results and back-offs kept; far above any realistic number of sessions on one developer machine.</summary>
    internal const int MaxEntries = 10_000;

    private readonly Lock _gatesLock = new();
    private readonly Dictionary<string, Gate> _gates = [];
    private readonly ExpiringStore<string, SessionRefreshResult> _results;
    private readonly ExpiringStore<string, string> _backoffs;

    public SessionRefreshState(TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(time);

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

    internal bool TryGetResult(string tokenKey, out SessionRefreshResult result) => _results.TryGet(tokenKey, out result!);

    internal bool HasBackoff(string sessionId) => _backoffs.TryGet(sessionId, out _);

    internal void Record(string sessionId, string tokenKey, SessionRefreshResult result, SessionOptions options)
    {
        switch (result)
        {
            case SessionRefreshResult.Deferred:
                _backoffs.Set(sessionId, string.Empty, options.RefreshFailureBackoff);
                break;

            default:
                _results.Set(tokenKey, result, options.RefreshResultCacheDuration);
                _backoffs.Remove(sessionId);
                break;
        }
    }

    internal Gate Enter(string sessionId)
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

    internal void Leave(string sessionId, Gate gate)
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

    internal sealed class Gate
    {
        public SemaphoreSlim Semaphore { get; } = new(1, 1);

        public int Users { get; set; }
    }
}
