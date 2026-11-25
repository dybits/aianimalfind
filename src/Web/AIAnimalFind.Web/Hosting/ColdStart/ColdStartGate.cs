using Microsoft.Extensions.Options;

namespace AIAnimalFind.Web.Hosting.ColdStart;

/// <summary>What Web believes about the path to the backend.</summary>
internal enum ColdStartState
{
    /// <summary>Nothing is known (start, or the last answer is older than <c>WarmFor</c>).</summary>
    Unknown,

    /// <summary>A background probe is waiting for the backend.</summary>
    Waking,

    /// <summary>A call succeeded a moment ago.</summary>
    Ready,

    /// <summary>The probe gave up a moment ago.</summary>
    Failed,
}

/// <summary>
/// One shared, in-memory answer per instance to "is the path to the backend warm?". Thread-safe and never blocking; the state expires by time
/// (<see cref="ColdStartOptions.WarmFor"/>, <see cref="ColdStartOptions.FailedFor"/>). Holds no personal data.
/// </summary>
internal sealed class ColdStartGate(TimeProvider time, IOptions<ColdStartOptions> options)
{
    private readonly Lock _lock = new();
    private ColdStartState _state = ColdStartState.Unknown;
    private DateTimeOffset _until;

    /// <summary>The state now (expired states read as <see cref="ColdStartState.Unknown"/>).</summary>
    public ColdStartState Current
    {
        get
        {
            lock (_lock)
            {
                Expire();
                return _state;
            }
        }
    }

    /// <summary>A call succeeded: the path is warm for <see cref="ColdStartOptions.WarmFor"/>.</summary>
    public void MarkReady()
    {
        lock (_lock)
        {
            _state = ColdStartState.Ready;
            _until = time.GetUtcNow() + options.Value.WarmFor;
        }
    }

    /// <summary>A call on a warm path failed: the path is not trusted any more.</summary>
    public void MarkSuspect()
    {
        lock (_lock)
        {
            Expire();
            if (_state == ColdStartState.Ready)
            {
                _state = ColdStartState.Unknown;
            }
        }
    }

    // Invariant: Waking has no expiry of its own. It always ends, because the single probe is bounded by MaxWait (and by ApplicationStopping)
    // and calls CompleteWake in every case, success or not.

    /// <summary>True for exactly one caller while the state is <see cref="ColdStartState.Unknown"/>: that caller starts the probe.</summary>
    public bool TryBeginWake()
    {
        lock (_lock)
        {
            Expire();
            if (_state != ColdStartState.Unknown)
            {
                return false;
            }

            _state = ColdStartState.Waking;
            return true;
        }
    }

    /// <summary>The probe ended: ready, or failed for <see cref="ColdStartOptions.FailedFor"/>.</summary>
    public void CompleteWake(bool success)
    {
        lock (_lock)
        {
            if (success)
            {
                _state = ColdStartState.Ready;
                _until = time.GetUtcNow() + options.Value.WarmFor;
            }
            else
            {
                _state = ColdStartState.Failed;
                _until = time.GetUtcNow() + options.Value.FailedFor;
            }
        }
    }

    private void Expire()
    {
        if (_state is ColdStartState.Ready or ColdStartState.Failed && time.GetUtcNow() >= _until)
        {
            _state = ColdStartState.Unknown;
        }
    }
}
