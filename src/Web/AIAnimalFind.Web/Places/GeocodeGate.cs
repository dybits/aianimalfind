using Microsoft.Extensions.Options;

namespace AIAnimalFind.Web.Places;

/// <summary>
/// The one door to the geocoder for the whole application (Nominatim policy: at most one request per second). One request at a time, at
/// least <see cref="GeocodingOptions.MinInterval"/> between the end of one and the start of the next; a caller waits for its turn at most
/// <c>maxWait</c> and at most <see cref="MaxWaiters"/> callers wait at all, otherwise it is told "busy" at once. In-process on purpose:
/// Web is a single instance (ADR-0011, ADR-0019). Time comes from <see cref="TimeProvider"/>.
/// </summary>
internal sealed class GeocodeGate(TimeProvider time, IOptions<GeocodingOptions> options) : IDisposable
{
    /// <summary>The most callers that wait for their turn.</summary>
    internal const int MaxWaiters = 4;

    private readonly SemaphoreSlim _turn = new(1, 1);
    private int _waiting;
    private DateTimeOffset _lastEnd = DateTimeOffset.MinValue;

    /// <summary>Waits for the turn. Returns null when the wait would exceed <paramref name="maxWait"/> or too many callers are already waiting.</summary>
    /// <param name="maxWait">The longest the caller waits, spacing included.</param>
    /// <param name="cancellationToken">The caller's token.</param>
    public async Task<IDisposable?> EnterAsync(TimeSpan maxWait, CancellationToken cancellationToken)
    {
        var deadline = time.GetUtcNow() + maxWait;

        if (Interlocked.Increment(ref _waiting) > MaxWaiters + 1)
        {
            // One of the counted callers is the one that holds the turn, so MaxWaiters + 1 are inside in total.
            Interlocked.Decrement(ref _waiting);
            return null;
        }

        var acquired = false;
        var leased = false;
        try
        {
            using var waitLimit = new CancellationTokenSource(maxWait, time);
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, waitLimit.Token);
            try
            {
                await _turn.WaitAsync(linked.Token);
                acquired = true;
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                return null;
            }

            var pause = _lastEnd + options.Value.MinInterval - time.GetUtcNow();
            if (pause > TimeSpan.Zero)
            {
                if (time.GetUtcNow() + pause > deadline)
                {
                    return null;
                }

                await Task.Delay(pause, time, cancellationToken);
            }

            leased = true;
            return new Lease(this);
        }
        finally
        {
            if (!leased)
            {
                if (acquired)
                {
                    _turn.Release();
                }

                Interlocked.Decrement(ref _waiting);
            }
        }
    }

    public void Dispose() => _turn.Dispose();

    private void Leave()
    {
        _lastEnd = time.GetUtcNow();
        _turn.Release();
        Interlocked.Decrement(ref _waiting);
    }

    private sealed class Lease(GeocodeGate gate) : IDisposable
    {
        private int _left;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _left, 1) == 0)
            {
                gate.Leave();
            }
        }
    }
}
