using Auth.Infrastructure.Audit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Auth.Infrastructure.Erasure;

/// <summary>
/// Completes the erasure calls to Main that did not succeed right after the commit (FEAT-010, ADR-0021).
/// <para>
/// One scan at start-up, then it waits for the earliest <c>NextAttemptAt</c> or for a signal. With nothing pending it waits for the
/// signal only - no timer - so a paused serverless database is never woken for nothing. A failed row is retried with the configured
/// backoff (the last step repeats) and is never given up: the story guarantees erasure within 30 days, so a row older than
/// <c>WarnAfter</c> is logged as a warning and older than <c>ErrorAfter</c> as an error. Main's route is idempotent.
/// </para>
/// </summary>
public sealed class ErasureDeliveryRetrier(
    IServiceScopeFactory scopes,
    ErasureDeliverySignal signal,
    IOptions<ErasureOptions> options,
    TimeProvider time,
    AuthAudit audit,
    ILogger<ErasureDeliveryRetrier> logger) : BackgroundService
{
    /// <summary>How many due rows one pass handles; more are picked up by the next pass at once.</summary>
    internal const int BatchSize = 100;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Do not hold up the start of the host with the first scan.
        await Task.Yield();

        // In Development the first pass can run before the start-up migration has created auth.UserErasures; that read fails, is logged by type and retried after the first backoff step.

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
#pragma warning disable CA1031 // By design: whatever the database or the call throws, the loop retries after the first backoff step.
            catch (Exception exception)
#pragma warning restore CA1031
            {
                // The database could not be used: try again after the first backoff step. Type only, never the message.
                ErasureRetrierLog.DataAccessFailed(logger, exception.GetType().Name);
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

    /// <summary>
    /// One pass: tries every due row (the delivery records success or the next attempt), refreshes the gauge and the log line, and returns
    /// the earliest next attempt of any pending row (<see langword="null"/> when nothing is pending).
    /// </summary>
    internal async Task<DateTimeOffset?> RunPassAsync(CancellationToken cancellationToken)
    {
        var settings = options.Value;

        await using var scope = scopes.CreateAsyncScope();
        var pendingRows = scope.ServiceProvider.GetRequiredService<IPendingErasureStore>();
        var delivery = scope.ServiceProvider.GetRequiredService<IMainErasureDelivery>();

        var due = await pendingRows.GetDueAsync(time.GetUtcNow(), BatchSize, cancellationToken);
        foreach (var erasure in due)
        {
            // One row at a time (a delivery is a single bounded call); a shutdown request is honoured between rows through the token.
            cancellationToken.ThrowIfCancellationRequested();
            await delivery.TryDeliverAsync(erasure.UserId, cancellationToken);
        }

        var summary = await pendingRows.GetSummaryAsync(cancellationToken);
        audit.SetErasurePending(summary.Count);
        if (summary.Count == 0)
        {
            return null;
        }

        var age = summary.Oldest is { } oldest ? time.GetUtcNow() - oldest : TimeSpan.Zero;
        var level = age >= settings.ErrorAfter ? LogLevel.Error : age >= settings.WarnAfter ? LogLevel.Warning : LogLevel.Information;
        audit.UserErasurePending(level, summary.Count, (long)age.TotalHours);

        return await pendingRows.GetEarliestNextAttemptAsync(cancellationToken);
    }

    private async Task WaitAsync(DateTimeOffset? next, CancellationToken cancellationToken)
    {
        if (next is null)
        {
            // Nothing pending: no timer, only the signal of a new deletion.
            await signal.WaitAsync(cancellationToken);
            return;
        }

        var delay = next.Value - time.GetUtcNow();
        if (delay <= TimeSpan.Zero)
        {
            // A zero or negative delay (a row that is already due) simply runs the next pass at once. That cannot spin: a row whose
            // call failed always gets a future NextAttemptAt (now + backoff) from the delivery, so it is not due again in the same instant.
            return;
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

internal static partial class ErasureRetrierLog
{
    [LoggerMessage(EventId = 3603, Level = LogLevel.Warning, Message = "The erasure retrier could not read or write the database; it tries again after the first backoff step. ExceptionType={ExceptionType}")]
    public static partial void DataAccessFailed(ILogger logger, string exceptionType);
}
