namespace Main.Infrastructure.Imaging;

/// <summary>
/// Limits how many images are decoded at the same time in the whole process (two): a decode of a large photo takes memory and CPU,
/// and a burst of uploads must not exhaust them (R-3, DoS). A waiting caller can be cancelled; a granted slot is released by disposing
/// the lease.
/// </summary>
public sealed class ImageProcessingGate : IDisposable
{
    /// <summary>The number of images decoded at the same time.</summary>
    public const int DefaultConcurrency = 2;

    /// <summary>How long a caller waits for a slot before it is told to try again later (SEC-F5A-01).</summary>
    public static readonly TimeSpan DefaultWaitTimeout = TimeSpan.FromSeconds(15);

    private readonly SemaphoreSlim _slots;
    private readonly TimeSpan _waitTimeout;

    public ImageProcessingGate()
        : this(DefaultConcurrency)
    {
    }

    public ImageProcessingGate(int concurrency)
        : this(concurrency, DefaultWaitTimeout)
    {
    }

    public ImageProcessingGate(int concurrency, TimeSpan waitTimeout)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(concurrency, 1);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(waitTimeout, TimeSpan.Zero);
        _waitTimeout = waitTimeout;
        _slots = new SemaphoreSlim(concurrency, concurrency);
    }

    /// <summary>The number of slots that are free right now.</summary>
    public int Available => _slots.CurrentCount;

    /// <summary>Waits for a free slot. Dispose the result to give it back.</summary>
    /// <exception cref="OperationCanceledException">The token was cancelled while waiting; no slot is held.</exception>
    /// <exception cref="Main.Application.Photos.ImageProcessingBusyException">No slot became free within the wait timeout; no slot is held.</exception>
    public async Task<IDisposable> EnterAsync(CancellationToken cancellationToken)
    {
        if (!await _slots.WaitAsync(_waitTimeout, cancellationToken))
        {
            throw new Main.Application.Photos.ImageProcessingBusyException();
        }

        return new Lease(_slots);
    }

    public void Dispose() => _slots.Dispose();

    private sealed class Lease(SemaphoreSlim slots) : IDisposable
    {
        private int _released;

        public void Dispose()
        {
            // Releasing twice would hand out a slot that does not exist.
            if (Interlocked.Exchange(ref _released, 1) == 0)
            {
                slots.Release();
            }
        }
    }
}
