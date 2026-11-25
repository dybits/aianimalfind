using AIAnimalFind.Web.Main;
using Microsoft.Extensions.Options;

namespace AIAnimalFind.Web.Hosting.ColdStart;

/// <summary>How one background probe attempt ended.</summary>
internal enum WakeOutcome
{
    /// <summary>Main answered: the path is warm.</summary>
    Ready,

    /// <summary>Not yet (the backend is still waking up): ask again after the retry delay.</summary>
    Transient,

    /// <summary>A real answer that is not a success (4xx, a plain 500): waiting longer will not help.</summary>
    Failed,
}

/// <summary>The log events of the cold-start handling (7410-7412). No address, no token, no personal data.</summary>
internal static partial class ColdStartLog
{
    [LoggerMessage(EventId = 7410, EventName = "ColdStartWakeStarted", Level = LogLevel.Information, Message = "Cold start: a background probe of {Path} started.")]
    public static partial void WakeStarted(ILogger logger, string path);

    [LoggerMessage(EventId = 7411, EventName = "ColdStartWakeFinished", Level = LogLevel.Information, Message = "Cold start: the probe of {Path} finished with {Outcome} after {ElapsedMs} ms.")]
    public static partial void WakeFinished(ILogger logger, string path, string outcome, long elapsedMs);

    [LoggerMessage(EventId = 7412, EventName = "ColdStartWriteRepeated", Level = LogLevel.Information, Message = "Cold start: {Operation} is sent once more because {Reason}.")]
    public static partial void WriteRepeated(ILogger logger, string operation, string reason);
}

/// <summary>
/// Starts at most one background probe at a time (single flight) when a read finds the backend cold. The probe asks Main for the newest listing
/// (anonymous, no browser) every <see cref="ColdStartOptions.RetryDelay"/> until Main answers, a real failure arrives, the overall wait ends or the
/// app stops. On success the gate turns <see cref="ColdStartState.Ready"/> and the shared recent-listings answer is dropped. No exception escapes.
/// </summary>
internal sealed class ColdStartWaker(
    ColdStartGate gate,
    IServiceScopeFactory scopes,
    IOptions<ColdStartOptions> options,
    TimeProvider time,
    RecentListingsCache recent,
    ILogger<ColdStartWaker> logger,
    IHostApplicationLifetime? lifetime = null)
{
    internal const string MainPath = "main";

    /// <summary>The task of the latest probe (for tests and shutdown); completed when no probe runs.</summary>
    internal Task LastRun { get; private set; } = Task.CompletedTask;

    /// <summary>Starts the probe when none runs and none finished a moment ago. Returns at once.</summary>
    public void EnsureStarted()
    {
        if (!gate.TryBeginWake())
        {
            return;
        }

        // The probe belongs to no visitor: it must not inherit the request context of the one who started it (the AsyncLocal of
        // IHttpContextAccessor would make the handler stamp that visitor's address as X-Forwarded-For on the shared probe, SEC-019-01).
        using (ExecutionContext.SuppressFlow())
        {
            LastRun = Task.Run(() => RunAsync());
        }
    }

    internal async Task RunAsync()
    {
        var started = time.GetTimestamp();
        var success = false;
        var outcome = "failed";
        ColdStartLog.WakeStarted(logger, MainPath);

        try
        {
            using var limit = TimedToken.Create(time, options.Value.MaxWait, lifetime?.ApplicationStopping ?? CancellationToken.None);
            while (true)
            {
                WakeOutcome attempt;
                var scope = scopes.CreateAsyncScope();
                await using (scope)
                {
                    attempt = await scope.ServiceProvider.GetRequiredService<IMainApiClient>().WakeAsync(limit.Token);
                }

                if (attempt == WakeOutcome.Ready)
                {
                    success = true;
                    outcome = "ready";
                    break;
                }

                if (attempt == WakeOutcome.Failed)
                {
                    outcome = "failed";
                    break;
                }

                await Task.Delay(options.Value.RetryDelay, time, limit.Token);
            }
        }
        catch (OperationCanceledException)
        {
            outcome = lifetime?.ApplicationStopping.IsCancellationRequested == true ? "stopped" : "timeout";
        }
        catch (Exception)
        {
            outcome = "error";
        }

        if (success)
        {
            recent.Clear();
        }

        gate.CompleteWake(success);
        var elapsedMs = (long)time.GetElapsedTime(started).TotalMilliseconds;
        ColdStartLog.WakeFinished(logger, MainPath, outcome, elapsedMs);
    }
}

/// <summary>
/// What a client needs for the cold-start rules, in one object: the shared gate, the budget of the current request, the waker and the options.
/// A client built without it (older tests) behaves as before.
/// </summary>
internal sealed class ColdStartContext(
    ColdStartGate gate,
    ColdStartDeadline deadline,
    ColdStartWaker waker,
    IOptions<ColdStartOptions> options,
    TimeProvider time)
{
    public ColdStartGate Gate { get; } = gate;

    public ColdStartDeadline Deadline { get; } = deadline;

    public ColdStartWaker Waker { get; } = waker;

    public ColdStartOptions Options => options.Value;

    public TimeProvider Time { get; } = time;
}
