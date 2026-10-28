using Main.Application.Email;
using Main.Application.Observability;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Main.Infrastructure.Email;

/// <summary>
/// Sends the e-mails in <c>main.EmailOutbox</c> (FEAT-011, ADR-0023), the same way the photo-folder retrier of FEAT-010 works:
/// one pass at start-up, then it sleeps until the time the last pass named (the earliest due row, or the end of the send budget) or until
/// a producer signals new work. With nothing pending it waits for the signal only - <b>no timer</b> - so a paused serverless database is
/// not woken for nothing. A pass that fails (the database or the provider could not be used) is repeated after the first backoff step;
/// the dispatcher never stops on its own.
/// </summary>
public sealed class EmailDispatcher(
    IServiceScopeFactory scopes,
    EmailDispatchSignal signal,
    IOptions<EmailOptions> options,
    TimeProvider time,
    ILogger<EmailDispatcher> logger) : BackgroundService
{
    /// <summary>The shortest wait between two passes, so a row that stays due cannot make the loop spin.</summary>
    internal static readonly TimeSpan MinimumGap = TimeSpan.FromSeconds(1);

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
                // The database could not be used: try again after the first backoff step. Type only, never the message.
                MainLog.DataAccessFailed(logger, exception.GetType().Name);
                next = time.GetUtcNow() + options.Value.BackoffAfter(1);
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

    /// <summary>One pass in a fresh scope; returns when the next pass is due (<see langword="null"/>: nothing pending).</summary>
    internal async Task<DateTimeOffset?> RunPassAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IEmailDispatchPass>().RunPassAsync(cancellationToken);
    }

    private async Task WaitAsync(DateTimeOffset? next, CancellationToken cancellationToken)
    {
        if (next is null)
        {
            // Nothing pending: no timer, only the signal of a new mail.
            await signal.WaitAsync(cancellationToken);
            return;
        }

        var delay = next.Value - time.GetUtcNow();
        if (delay < MinimumGap)
        {
            delay = MinimumGap;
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
