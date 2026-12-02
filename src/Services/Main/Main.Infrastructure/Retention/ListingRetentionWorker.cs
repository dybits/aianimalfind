using System.Threading.Channels;
using Main.Application.Listings.Retention;
using Main.Application.Observability;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Main.Infrastructure.Retention;

/// <summary>
/// An in-process wake-up for the purge worker (FEAT-028): a bounded channel of one that drops further writes, so <see cref="Notify"/> never blocks and many signals before the
/// worker wakes are one pass.
/// </summary>
public sealed class ListingRetentionSignal : IListingRetentionSignal
{
    private readonly Channel<bool> _channel = Channel.CreateBounded<bool>(new BoundedChannelOptions(1)
    {
        FullMode = BoundedChannelFullMode.DropWrite,
        SingleReader = true,
    });

    /// <inheritdoc/>
    public void Notify() => _channel.Writer.TryWrite(true);

    /// <summary>Completes when a signal is waiting (and consumes it).</summary>
    public async Task WaitAsync(CancellationToken cancellationToken) => _ = await _channel.Reader.ReadAsync(cancellationToken);
}

/// <summary>
/// Deletes soft-deleted listings for good (FEAT-028, ADR-0039). One loop: a pass after <see cref="RetentionOptions.StartDelay"/> (it finds what waited while the service was
/// down), then a pass whenever a delete signals and at least every <see cref="RetentionOptions.PassInterval"/> <b>while Main is awake</b>. There is no timer that wakes a sleeping
/// service and no endpoint that starts a pass: the worker only runs where the process is already running. A pass that fails is logged by exception type and repeated at the next
/// signal or interval; the worker never stops on its own. <see cref="RetentionOptions.Enabled"/> <see langword="false"/> makes it do nothing.
/// </summary>
public sealed class ListingRetentionWorker(
    IServiceScopeFactory scopes,
    ListingRetentionSignal signal,
    IOptions<RetentionOptions> options,
    TimeProvider time,
    ILogger<ListingRetentionWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var limits = options.Value;
        if (!limits.Enabled)
        {
            return;
        }

        try
        {
            // Do not hold up the start of the host with the first scan.
            await Task.Delay(limits.StartDelay, time, stoppingToken);

            while (!stoppingToken.IsCancellationRequested)
            {
                await RunPassSafelyAsync(stoppingToken);
                await WaitAsync(limits.PassInterval, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // The host is stopping.
        }
    }

    /// <summary>One pass in a fresh scope; a failure is logged by type and never thrown (cancellation excepted).</summary>
    internal async Task RunPassSafelyAsync(CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<IListingRetentionPass>().RunAsync(cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // The database could not be used: try again at the next signal or interval. Type only, never the message.
            MainLog.DataAccessFailed(logger, exception.GetType().Name);
        }
    }

    private async Task WaitAsync(TimeSpan interval, CancellationToken cancellationToken)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var signalled = signal.WaitAsync(linked.Token);
        var elapsed = Task.Delay(interval, time, linked.Token);
        await Task.WhenAny(signalled, elapsed);
        await linked.CancelAsync();

        // Observe the task that lost the race.
        try
        {
            await Task.WhenAll(signalled, elapsed);
        }
        catch (OperationCanceledException)
        {
            cancellationToken.ThrowIfCancellationRequested();
        }
    }
}
