namespace AIAnimalFind.Observability;

/// <summary>Lets one warning through per interval (a failing exporter would otherwise write a line per batch). Thread-safe.</summary>
internal sealed class WarningThrottle
{
    private readonly TimeProvider _time;
    private readonly TimeSpan _interval;
    private readonly Lock _gate = new();
    private long _lastAllowed;
    private bool _hasAllowed;

    /// <summary>Creates the throttle.</summary>
    /// <param name="time">The clock.</param>
    /// <param name="interval">The minimum time between two allowed warnings.</param>
    public WarningThrottle(TimeProvider time, TimeSpan interval)
    {
        ArgumentNullException.ThrowIfNull(time);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(interval, TimeSpan.Zero);

        _time = time;
        _interval = interval;
    }

    /// <summary>True when a warning may be written now (and starts a new interval).</summary>
    /// <returns>Whether the caller should log.</returns>
    public bool TryEnter()
    {
        lock (_gate)
        {
            var now = _time.GetTimestamp();
            if (_hasAllowed && _time.GetElapsedTime(_lastAllowed, now) < _interval)
            {
                return false;
            }

            _hasAllowed = true;
            _lastAllowed = now;
            return true;
        }
    }
}
