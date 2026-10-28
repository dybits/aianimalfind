using System.Threading.Channels;
using Main.Application.ContactRequests.Expiry;
using Main.Application.Observability;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Main.Infrastructure.ContactRequests;

/// <summary>
/// An in-process wake-up for the expiry worker (FEAT-011): a bounded channel of one that drops further writes, so
/// <see cref="Notify"/> never blocks and many signals before the worker wakes are one pass.
/// </summary>
public sealed class ContactRequestExpirySignal : IContactRequestExpirySignal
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
/// Stores the expiry of contact requests and purges old ones (FEAT-011, BR-5, Gate 2 Q3), the way the e-mail dispatcher and the
/// photo-folder retrier of FEAT-010 work: one pass at start-up (it finds what expired while the service was down), then it sleeps until the
/// time the last pass named (the earliest expiry of an Open request plus the batch delay) or until a new request is signalled. With no
/// open request it waits for the signal only - <b>no timer</b> - so a paused serverless database is never woken for nothing. A pass that
/// fails is repeated after <see cref="RetryAfterFailure"/>; the worker never stops on its own. Readers do not depend on it: an overdue
/// request is already Expired for every reader.
/// </summary>
public sealed class ContactRequestExpiryWorker(
    IServiceScopeFactory scopes,
    ContactRequestExpirySignal signal,
    TimeProvider time,
    ILogger<ContactRequestExpiryWorker> logger) : BackgroundService
{
    /// <summary>The shortest wait between two passes, so a request that stays due cannot make the loop spin.</summary>
    internal static readonly TimeSpan MinimumGap = TimeSpan.FromSeconds(1);

    /// <summary>The wait before a failed pass is repeated.</summary>
    internal static readonly TimeSpan RetryAfterFailure = TimeSpan.FromMinutes(1);

    /// <summary>The longest single sleep (Task.Delay cannot wait more than about 49.7 days).</summary>
    internal static readonly TimeSpan MaximumWait = TimeSpan.FromDays(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Do not hold up the start of the host with the first scan.
        await Task.Yield();

        while (!stoppingToken.IsCancellationRequested)
        {
            DateTimeOffset? next;
            try
            {
                next = await RunPassAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                // The database could not be used: try again later. Type only, never the message.
                MainLog.DataAccessFailed(logger, exception.GetType().Name);
                next = time.GetUtcNow() + RetryAfterFailure;
            }

            try
            {
                await WaitAsync(next, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
        }
    }

    /// <summary>One pass in a fresh scope; returns when the next pass is due (<see langword="null"/>: no request is open).</summary>
    internal async Task<DateTimeOffset?> RunPassAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IContactRequestExpiryPass>().RunPassAsync(cancellationToken);
    }

    private async Task WaitAsync(DateTimeOffset? next, CancellationToken cancellationToken)
    {
        if (next is null)
        {
            // Nothing is open: no timer, only the signal of a new request.
            await signal.WaitAsync(cancellationToken);
            return;
        }

        var delay = next.Value - time.GetUtcNow();
        if (delay < MinimumGap)
        {
            delay = MinimumGap;
        }

        // Task.Delay refuses more than about 49.7 days and a lifetime may be up to 90 days: wake earlier; the pass is cheap and names the next time again.
        if (delay > MaximumWait)
        {
            delay = MaximumWait;
        }

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var signalled = signal.WaitAsync(linked.Token);
        var elapsed = Task.Delay(delay, time, linked.Token);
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
