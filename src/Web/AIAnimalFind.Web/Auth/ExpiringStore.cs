namespace AIAnimalFind.Web.Auth;

/// <summary>
/// A small bounded dictionary whose entries expire by a <see cref="TimeProvider"/> (no hidden clock, no <c>IMemoryCache</c>; plan
/// deviation P1). Expired entries are dropped when they are read and in a sweep that runs at most every ten seconds on write;
/// when the store is still full the entry that expires first is dropped.
/// </summary>
internal sealed class ExpiringStore<TKey, TValue>(TimeProvider time, int maxEntries)
    where TKey : notnull
{
    private static readonly TimeSpan _sweepInterval = TimeSpan.FromSeconds(10);

    private readonly Lock _gate = new();
    private readonly Dictionary<TKey, (TValue Value, DateTimeOffset ExpiresAt)> _entries = [];
    private DateTimeOffset _nextSweep = DateTimeOffset.MinValue;

    public int Count
    {
        get
        {
            lock (_gate)
            {
                return _entries.Count;
            }
        }
    }

    public bool TryGet(TKey key, out TValue value)
    {
        lock (_gate)
        {
            if (_entries.TryGetValue(key, out var entry))
            {
                if (entry.ExpiresAt > time.GetUtcNow())
                {
                    value = entry.Value;
                    return true;
                }

                _entries.Remove(key);
            }
        }

        value = default!;
        return false;
    }

    public void Set(TKey key, TValue value, TimeSpan lifetime)
    {
        lock (_gate)
        {
            var now = time.GetUtcNow();
            if (now >= _nextSweep)
            {
                Sweep(now);
                _nextSweep = now + _sweepInterval;
            }

            if (_entries.Count >= maxEntries && !_entries.ContainsKey(key))
            {
                Sweep(now);
                if (_entries.Count >= maxEntries)
                {
                    var oldest = _entries.MinBy(entry => entry.Value.ExpiresAt).Key;
                    _entries.Remove(oldest);
                }
            }

            _entries[key] = (value, now + lifetime);
        }
    }

    public void Remove(TKey key)
    {
        lock (_gate)
        {
            _entries.Remove(key);
        }
    }

    private void Sweep(DateTimeOffset now)
    {
        var expired = _entries.Where(entry => entry.Value.ExpiresAt <= now).Select(entry => entry.Key).ToList();
        foreach (var key in expired)
        {
            _entries.Remove(key);
        }
    }
}
