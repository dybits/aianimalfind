using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using AIAnimalFind.Web.Auth;
using AIAnimalFind.Web.Main;
using Microsoft.Extensions.Options;

namespace AIAnimalFind.Web.Places;

/// <summary>How an address search ended.</summary>
internal enum PlaceSearchStatus
{
    /// <summary>Places were found (the list may be empty).</summary>
    Found,

    /// <summary>The text was refused before anything was asked of the geocoder; see <see cref="PlaceQueryProblem"/>.</summary>
    Invalid,

    /// <summary>The person searched too often; see <see cref="PlaceSearchResult.RetryAfter"/>.</summary>
    RateLimited,

    /// <summary>The geocoder could not be asked or did not answer (timeout, busy gate, error, back-off).</summary>
    Unavailable,

    /// <summary>Address search is switched off by configuration.</summary>
    Disabled,
}

/// <summary>Why a text was refused.</summary>
internal enum PlaceQueryProblem
{
    None,
    TooShort,
    TooLong,
    UnsafeCharacters,
}

/// <summary>The answer of <see cref="IPlaceSearchService"/>.</summary>
internal sealed record PlaceSearchResult(PlaceSearchStatus Status, IReadOnlyList<PlaceSuggestion> Items, PlaceQueryProblem Problem = PlaceQueryProblem.None, TimeSpan RetryAfter = default)
{
    public static PlaceSearchResult Found(IReadOnlyList<PlaceSuggestion> items) => new(PlaceSearchStatus.Found, items);

    public static PlaceSearchResult Invalid(PlaceQueryProblem problem) => new(PlaceSearchStatus.Invalid, [], problem);

    public static PlaceSearchResult RateLimited(TimeSpan retryAfter) => new(PlaceSearchStatus.RateLimited, [], RetryAfter: retryAfter);

    public static PlaceSearchResult Unavailable() => new(PlaceSearchStatus.Unavailable, []);

    public static PlaceSearchResult Disabled() => new(PlaceSearchStatus.Disabled, []);
}

/// <summary>The address search used by the JSON endpoint and by the form posts of the picker pages.</summary>
internal interface IPlaceSearchService
{
    /// <summary>Whether address search is switched on.</summary>
    bool Enabled { get; }

    /// <summary>Searches for places. Never throws for a geocoder failure.</summary>
    /// <param name="query">The text the person typed.</param>
    /// <param name="callerKey">Who is searching: <c>sub:&lt;id&gt;</c> for a signed-in person, <c>ip:&lt;address&gt;</c> otherwise (the rate-limit partition).</param>
    /// <param name="cancellationToken">The request token.</param>
    Task<PlaceSearchResult> SearchAsync(string? query, string callerKey, CancellationToken cancellationToken);
}

/// <summary>
/// Validate, limit per person, answer from the cache, otherwise ask the geocoder through the global gate (ADR-0019). The query is personal
/// data: it is never logged and the cache key is its SHA-256. A refusal from the geocoder (403 or 429) stops all requests for a while.
/// </summary>
internal sealed class PlaceSearchService : IPlaceSearchService
{
    /// <summary>The shortest search text, after trimming.</summary>
    public const int MinQueryLength = 3;

    /// <summary>The longest search text, after trimming.</summary>
    public const int MaxQueryLength = 100;

    /// <summary>The longest a caller waits for its turn at the geocoder.</summary>
    internal static readonly TimeSpan MaxGateWait = TimeSpan.FromSeconds(2);

    private readonly IPlaceSearchProvider _provider;
    private readonly GeocodeGate _gate;
    private readonly IOptions<GeocodingOptions> _options;
    private readonly TimeProvider _time;
    private readonly PlaceSearchMetrics _metrics;
    private readonly ILogger<PlaceSearchService> _logger;
    private readonly CallerRateLimiter _limiter;
    private readonly PlaceCache _cache;
    private long _backOffUntilTicks;

    public PlaceSearchService(
        IPlaceSearchProvider provider,
        GeocodeGate gate,
        IOptions<GeocodingOptions> options,
        TimeProvider time,
        PlaceSearchMetrics metrics,
        ILogger<PlaceSearchService> logger)
    {
        _provider = provider;
        _gate = gate;
        _options = options;
        _time = time;
        _metrics = metrics;
        _logger = logger;
        _limiter = new CallerRateLimiter(time, options.Value.PerCallerLimit, options.Value.PerCallerWindow);
        _cache = new PlaceCache(time, options.Value.CacheMaxEntries, evicted => PlaceSearchLog.CacheEvicted(logger, evicted));
    }

    public bool Enabled => _options.Value.Enabled;

    public async Task<PlaceSearchResult> SearchAsync(string? query, string callerKey, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(callerKey);

        var settings = _options.Value;
        if (!settings.Enabled)
        {
            return PlaceSearchResult.Disabled();
        }

        var normalised = Normalise(query, out var problem);
        if (normalised is null)
        {
            _metrics.Count("invalid");
            return PlaceSearchResult.Invalid(problem);
        }

        // Every attempt counts, also one that the cache answers: the limit protects the geocoder from a loop of identical requests too.
        if (!_limiter.TryAcquire(callerKey, out var retryAfter))
        {
            _metrics.Count("rate-limited");
            return PlaceSearchResult.RateLimited(retryAfter);
        }

        var key = CacheKey(normalised);
        if (_cache.TryGet(key, out var cached))
        {
            _metrics.Count("cache-hit");
            return PlaceSearchResult.Found(cached);
        }

        if (_time.GetUtcNow().UtcTicks < Interlocked.Read(ref _backOffUntilTicks))
        {
            _metrics.Count("unavailable");
            return PlaceSearchResult.Unavailable();
        }

        return await AskGeocoderAsync(normalised, key, settings, cancellationToken);
    }

    /// <summary>The text trimmed and with runs of white space collapsed, or null (and the reason) when it must be refused.</summary>
    internal static string? Normalise(string? query, out PlaceQueryProblem problem)
    {
        problem = PlaceQueryProblem.None;
        var trimmed = query?.Trim() ?? string.Empty;
        if (trimmed.Length < MinQueryLength)
        {
            problem = PlaceQueryProblem.TooShort;
            return null;
        }

        if (trimmed.Length > MaxQueryLength)
        {
            problem = PlaceQueryProblem.TooLong;
            return null;
        }

        if (UnsafeText.HasUnsafeCharacters(trimmed, allowLineBreaks: false))
        {
            problem = PlaceQueryProblem.UnsafeCharacters;
            return null;
        }

        var collapsed = string.Join(' ', trimmed.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (collapsed.Length < MinQueryLength)
        {
            problem = PlaceQueryProblem.TooShort;
            return null;
        }

        return collapsed;
    }

    /// <summary>The cache key: SHA-256 of the lower-cased normalised text, as hex. The text itself is never a key, a log value or a tag.</summary>
    internal static string CacheKey(string normalised) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(normalised.ToLowerInvariant())));

    private async Task<PlaceSearchResult> AskGeocoderAsync(string normalised, string key, GeocodingOptions settings, CancellationToken cancellationToken)
    {
        var started = _time.GetTimestamp();
        var gateWait = settings.Timeout < MaxGateWait ? settings.Timeout : MaxGateWait;

        using var lease = await _gate.EnterAsync(gateWait, cancellationToken);
        if (lease is null)
        {
            PlaceSearchLog.GateBusy(_logger);
            _metrics.Count("busy");
            return PlaceSearchResult.Unavailable();
        }

        // Another caller with the same text may have filled the cache while this one waited for its turn.
        if (_cache.TryGet(key, out var filled))
        {
            _metrics.Count("cache-hit");
            return PlaceSearchResult.Found(filled);
        }

        // The waiting counts against the budget; a call that waited long still gets a fair chance, but never more than the whole budget.
        var floor = settings.Timeout < MaxGateWait ? settings.Timeout : MaxGateWait;
        var remaining = settings.Timeout - _time.GetElapsedTime(started);
        var budget = remaining < floor ? floor : remaining;

        var call = _time.GetTimestamp();
        ProviderResult result;
        try
        {
            result = await _provider.SearchAsync(normalised, budget, cancellationToken);
        }
        finally
        {
            _metrics.UpstreamDuration.Record(_time.GetElapsedTime(call).TotalMilliseconds);
        }

        switch (result.Kind)
        {
            case ProviderOutcomeKind.Found:
                _cache.Set(key, result.Items, result.Items.Count == 0 ? settings.EmptyCacheDuration : settings.CacheDuration);
                _metrics.Count(result.Items.Count == 0 ? "upstream-empty" : "upstream-ok");
                return PlaceSearchResult.Found(result.Items);

            case ProviderOutcomeKind.Refused:
                Interlocked.Exchange(ref _backOffUntilTicks, (_time.GetUtcNow() + settings.BackOff).UtcTicks);
                PlaceSearchLog.UpstreamRefused(_logger, result.StatusCode ?? 0, (int)settings.BackOff.TotalSeconds);
                _metrics.Count("unavailable");
                return PlaceSearchResult.Unavailable();

            default:
                PlaceSearchLog.UpstreamFailed(_logger, result.Reason ?? "unknown", result.StatusCode);
                _metrics.Count("unavailable");
                return PlaceSearchResult.Unavailable();
        }
    }
}

/// <summary>A sliding window of searches per person. In memory; a person is <c>sub:&lt;id&gt;</c> or <c>ip:&lt;address&gt;</c>.</summary>
internal sealed class CallerRateLimiter(TimeProvider time, int limit, TimeSpan window)
{
    /// <summary>The most people tracked at once; beyond this, expired ones are dropped and, if still full, new people are refused.</summary>
    internal const int MaxCallers = 20_000;

    private readonly Dictionary<string, Queue<DateTimeOffset>> _callers = new(StringComparer.Ordinal);
    private readonly Lock _lock = new();

    public bool TryAcquire(string callerKey, out TimeSpan retryAfter)
    {
        retryAfter = TimeSpan.Zero;
        var now = time.GetUtcNow();

        lock (_lock)
        {
            if (!_callers.TryGetValue(callerKey, out var times))
            {
                if (_callers.Count >= MaxCallers)
                {
                    Prune(now);
                    if (_callers.Count >= MaxCallers)
                    {
                        retryAfter = window;
                        return false;
                    }
                }

                times = new Queue<DateTimeOffset>();
                _callers[callerKey] = times;
            }

            while (times.Count > 0 && now - times.Peek() >= window)
            {
                times.Dequeue();
            }

            if (times.Count >= limit)
            {
                var wait = times.Peek() + window - now;
                retryAfter = TimeSpan.FromSeconds(Math.Max(1, Math.Ceiling(wait.TotalSeconds)));
                return false;
            }

            times.Enqueue(now);
            return true;
        }
    }

    private void Prune(DateTimeOffset now)
    {
        foreach (var key in _callers.Where(entry => entry.Value.Count == 0 || (now - entry.Value.Peek() >= window && now - entry.Value.Last() >= window)).Select(entry => entry.Key).ToList())
        {
            _callers.Remove(key);
        }
    }
}

/// <summary>A bounded in-memory cache of result lists by hashed query, with one lifetime for results and a shorter one for "nothing found".</summary>
internal sealed class PlaceCache(TimeProvider time, int maxEntries, Action<int>? onEvicted = null)
{
    private readonly Dictionary<string, Entry> _entries = new(StringComparer.Ordinal);
    private readonly Lock _lock = new();

    internal int Count
    {
        get
        {
            lock (_lock)
            {
                return _entries.Count;
            }
        }
    }

    public bool TryGet(string key, out IReadOnlyList<PlaceSuggestion> items)
    {
        lock (_lock)
        {
            if (_entries.TryGetValue(key, out var entry))
            {
                if (entry.ExpiresAt > time.GetUtcNow())
                {
                    items = entry.Items;
                    return true;
                }

                _entries.Remove(key);
            }
        }

        items = [];
        return false;
    }

    public void Set(string key, IReadOnlyList<PlaceSuggestion> items, TimeSpan lifetime)
    {
        var now = time.GetUtcNow();
        var removed = 0;

        lock (_lock)
        {
            if (!_entries.ContainsKey(key) && _entries.Count >= maxEntries)
            {
                foreach (var expired in _entries.Where(entry => entry.Value.ExpiresAt <= now).Select(entry => entry.Key).ToList())
                {
                    _entries.Remove(expired);
                    removed++;
                }

                while (_entries.Count >= maxEntries)
                {
                    var oldest = _entries.MinBy(entry => entry.Value.StoredAt).Key;
                    _entries.Remove(oldest);
                    removed++;
                }
            }

            _entries[key] = new Entry(items, now + lifetime, now);
        }

        if (removed > 0)
        {
            onEvicted?.Invoke(removed);
        }
    }

    private sealed record Entry(IReadOnlyList<PlaceSuggestion> Items, DateTimeOffset ExpiresAt, DateTimeOffset StoredAt);
}

/// <summary>Builds the rate-limit partition key of a request: the signed-in person's <c>sub</c> only (the callers are signed in; SEC-F8A-01).</summary>
internal static class PlaceCaller
{
    public static string KeyOf(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var subject = context.User.FindFirst(SessionCookie.SubjectClaim)?.Value;
        if (context.User.Identity?.IsAuthenticated != true || string.IsNullOrEmpty(subject))
        {
            throw new InvalidOperationException("The address search needs a signed-in person.");
        }

        return "sub:" + subject;
    }
}
