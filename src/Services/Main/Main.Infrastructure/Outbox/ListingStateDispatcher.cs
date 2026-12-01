using System.Threading.Channels;
using Main.Application.Abstractions;
using Main.Infrastructure.Erasure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Main.Infrastructure.Outbox;

/// <summary>One delivery pass over the pending outbox rows (implemented by <see cref="ListingStatePublisher"/>; a seam for the dispatcher tests).</summary>
internal interface IListingStatePass
{
    /// <summary>Runs a pass, repeating it on failure. Returns <see langword="true"/> when nothing is left pending.</summary>
    Task<bool> PublishPendingAsync(CancellationToken cancellationToken);
}

/// <summary>
/// The in-process dispatcher of ADR-0016. A handler calls <see cref="Notify"/> after its commit; the dispatcher then delivers the
/// pending outbox rows (see <see cref="ListingStatePublisher"/>). It also sweeps once at start-up for rows left by a crash.
/// <para>
/// ADR-0038: when a pass gives up (rows still pending), the dispatcher signals itself once more after the next step of
/// <c>Erasure:RetryBackoff</c> (the last step repeats), so an erasure tombstone is not left waiting for the next change or restart. The re-arm exists only
/// while Main is awake and rows are pending: a successful pass cancels it, and nothing is armed afterwards, so an idle Main never wakes the serverless database.
/// </para>
/// </summary>
internal sealed class ListingStateDispatcher(
    IServiceScopeFactory scopes,
    ILogger<ListingStateDispatcher> logger,
    TimeProvider time,
    IOptions<ErasureOptions> erasureOptions) : BackgroundService, IListingStateSignal
{
    // Capacity one with DropWrite: any number of signals while a pass runs collapse into one more pass.
    private readonly Channel<bool> _signals = Channel.CreateBounded<bool>(new BoundedChannelOptions(1)
    {
        FullMode = BoundedChannelFullMode.DropWrite,
        SingleReader = true,
    });

    private CancellationTokenSource? _rearm;
    // Touched only by the ExecuteAsync loop (one thread), so it needs no synchronisation.
    private int _failedPasses;

    public void Notify() => _signals.Writer.TryWrite(true);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // The start-up sweep.
        _signals.Writer.TryWrite(true);

        try
        {
            while (await _signals.Reader.WaitToReadAsync(stoppingToken))
            {
                _signals.Reader.TryRead(out _);
                var delivered = await RunPassAsync(stoppingToken);
                if (delivered)
                {
                    _failedPasses = 0;
                    CancelRearm();
                }
                else
                {
                    _failedPasses++;
                    Rearm(stoppingToken);
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Shutdown.
        }
        finally
        {
            CancelRearm();
        }
    }

    private void Rearm(CancellationToken stoppingToken)
    {
        if (_rearm is not null)
        {
            // One wait at a time.
            return;
        }

        var delay = erasureOptions.Value.BackoffAfter(_failedPasses);
        OutboxLog.Rearmed(logger, delay);
        var source = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        _rearm = source;
        _ = WaitAndNotifyAsync(source, delay);
    }

    private async Task WaitAndNotifyAsync(CancellationTokenSource source, TimeSpan delay)
    {
        try
        {
            await Task.Delay(delay, time, source.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        // The wait is over: the next failed pass may arm again.
        if (ReferenceEquals(Interlocked.CompareExchange(ref _rearm, null, source), source))
        {
            source.Dispose();
            Notify();
        }
    }

    private void CancelRearm()
    {
        var source = Interlocked.Exchange(ref _rearm, null);
        if (source is not null)
        {
            source.Cancel();
            source.Dispose();
        }
    }

    private async Task<bool> RunPassAsync(CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            return await scope.ServiceProvider.GetRequiredService<IListingStatePass>().PublishPendingAsync(cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            OutboxLog.PassFailed(logger, null, exception.GetType().Name);
            return false;
        }
    }
}
