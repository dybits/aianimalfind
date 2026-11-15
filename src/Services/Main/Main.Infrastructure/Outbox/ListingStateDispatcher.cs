using System.Threading.Channels;
using Main.Application.Abstractions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Main.Infrastructure.Outbox;

/// <summary>
/// The in-process dispatcher of ADR-0016. A handler calls <see cref="Notify"/> after its commit; the dispatcher then delivers the
/// pending outbox rows (see <see cref="ListingStatePublisher"/>). It also sweeps once at start-up for rows left by a crash. It has no
/// timer and never polls, so an idle Main never wakes the serverless database.
/// </summary>
internal sealed class ListingStateDispatcher(IServiceScopeFactory scopes, ILogger<ListingStateDispatcher> logger) : BackgroundService, IListingStateSignal
{
    // Capacity one with DropWrite: any number of signals while a pass runs collapse into one more pass.
    private readonly Channel<bool> _signals = Channel.CreateBounded<bool>(new BoundedChannelOptions(1)
    {
        FullMode = BoundedChannelFullMode.DropWrite,
        SingleReader = true,
    });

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
                await RunPassAsync(stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Shutdown.
        }
    }

    private async Task RunPassAsync(CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<ListingStatePublisher>().PublishPendingAsync(cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            OutboxLog.PassFailed(logger, null, exception.GetType().Name);
        }
    }
}
