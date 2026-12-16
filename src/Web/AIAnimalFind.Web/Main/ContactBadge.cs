using System.Collections.Concurrent;
using System.Security.Claims;
using AIAnimalFind.Web.Auth;

namespace AIAnimalFind.Web.Main;

/// <summary>
/// The number of open contact requests waiting for the signed-in person's answer, for the "Contact requests (n)" menu entry (FEAT-011, US-2).
/// A visitor has none and nothing is asked for a visitor.
/// </summary>
internal interface IContactBadge
{
    /// <summary>The number of open received requests, or <see langword="null"/> for a visitor or when it cannot be told (the menu then shows no number).</summary>
    Task<int?> GetReceivedOpenAsync(ClaimsPrincipal user, CancellationToken cancellationToken);

    /// <summary>Forgets the stored number of this person's session, so the next page asks again (after an answer).</summary>
    void Invalidate(ClaimsPrincipal user);
}

/// <summary>
/// Keeps the number for 60 seconds per session, in memory (a menu on every page must not call Main on every page). A failed or unusable
/// answer is kept for the same time as "unknown", so a Main outage is not asked again on every page. Bounded: when it holds too many
/// entries the expired ones are dropped first. Nothing here is personal: a session id and a count.
/// </summary>
internal sealed class ContactBadgeCache(TimeProvider time)
{
    /// <summary>How long a stored number is used (the contract of the menu: 60 seconds).</summary>
    internal static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(60);

    /// <summary>The most sessions kept; beyond this the expired ones are swept and, if still full, the cache starts over.</summary>
    internal const int MaxEntries = 10_000;

    private readonly ConcurrentDictionary<string, (int? Count, DateTimeOffset Until)> _entries = new(StringComparer.Ordinal);

    internal int Count => _entries.Count;

    public bool TryGet(string sessionId, out int? count)
    {
        if (_entries.TryGetValue(sessionId, out var entry) && entry.Until > time.GetUtcNow())
        {
            count = entry.Count;
            return true;
        }

        count = null;
        return false;
    }

    public void Set(string sessionId, int? count)
    {
        if (_entries.Count >= MaxEntries)
        {
            var now = time.GetUtcNow();
            foreach (var pair in _entries.Where(pair => pair.Value.Until <= now))
            {
                _entries.TryRemove(pair.Key, out _);
            }

            if (_entries.Count >= MaxEntries)
            {
                _entries.Clear();
            }
        }

        _entries[sessionId] = (count, time.GetUtcNow() + Lifetime);
    }

    public void Remove(string sessionId) => _entries.TryRemove(sessionId, out _);
}

/// <summary>The scoped reader of the badge: asks Main through the typed client (with the person's token) and keeps the answer in <see cref="ContactBadgeCache"/>.</summary>
internal sealed class ContactBadge(IMainApiClient main, ContactBadgeCache cache) : IContactBadge
{
    public async Task<int?> GetReceivedOpenAsync(ClaimsPrincipal user, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(user);

        if (user.Identity?.IsAuthenticated != true)
        {
            return null;
        }

        var sessionId = user.FindFirst(SessionCookie.SessionIdClaim)?.Value;
        if (sessionId is not null && cache.TryGet(sessionId, out var stored))
        {
            return stored;
        }

        var result = await main.GetContactSummaryAsync(cancellationToken);
        int? count = result.IsSuccess ? Math.Max(0, result.Value.ReceivedOpen) : null;

        // A sleeping Main is not an answer: nothing is stored, so the next page asks again as soon as Main is up.
        if (sessionId is not null && !(result.IsSuccess is false && result.Failure.Reason == MainUnavailableReason.Waking))
        {
            cache.Set(sessionId, count);
        }

        return count;
    }

    public void Invalidate(ClaimsPrincipal user)
    {
        ArgumentNullException.ThrowIfNull(user);

        if (user.FindFirst(SessionCookie.SessionIdClaim)?.Value is { } sessionId)
        {
            cache.Remove(sessionId);
        }
    }
}
