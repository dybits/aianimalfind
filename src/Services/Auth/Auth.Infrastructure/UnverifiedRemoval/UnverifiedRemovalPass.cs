using Auth.Infrastructure.Erasure;
using Auth.Infrastructure.Persistence;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Auth.Infrastructure.UnverifiedRemoval;

/// <summary>
/// One run of the automatic removal (FEAT-040, ADR-0043, 02-architecture 2.2), ports only so every step is unit-testable. When in doubt, the account is
/// kept: any answer of Main that is not a clear "unused", a failed question, a clock that differs, too many due accounts, a lock that is not granted.
/// <list type="number">
/// <item><c>Mode = Off</c>: nothing at all, not even a read.</item>
/// <item>The clock of this service and of the database must agree within 5 minutes.</item>
/// <item>Claim the run in the single state row (one run in 20 hours, whatever the number of replicas); after a pause of more than 3 days every moment that is nearer than 2 days moves to 2 days from now; staff moments are cleared.</item>
/// <item>Give a moment to at most 50 candidates that have none, after Main said "unused"; Main says "used": mark as kept.</item>
/// <item>Count the due accounts; more than <c>StopAbove</c>: log an error and remove nobody.</item>
/// <item><c>Mode = Remove</c>: at most <c>MaxPerRun</c> due accounts, oldest moment first, skipping those with a link of the last hour; Main is asked again; then the eraser re-checks everything under a lock.</item>
/// <item>One log line with the counts.</item>
/// </list>
/// Main may be asleep: the first question of a run is tried three times, 20 seconds apart; with no answer the run ends and the next one is in an hour.
/// A run ends after 4 minutes at the latest. A failure of one account is counted and the next follows. A cancellation by the host is never "keep": it propagates.
/// </summary>
internal sealed class UnverifiedRemovalPass(
    IUnverifiedRemovalStore store,
    ITransactionRunner transactions,
    IMainRemovalCheck main,
    IUnverifiedAccountEraser eraser,
    IOptions<UnverifiedRemovalOptions> options,
    TimeProvider time,
    UnverifiedRemovalMetrics metrics,
    ILogger<UnverifiedRemovalPass> logger)
{
    /// <summary>The two clocks must agree within this time (strictly more is an error).</summary>
    internal static readonly TimeSpan MaxClockDifference = TimeSpan.FromMinutes(5);

    /// <summary>The distance between two runs.</summary>
    internal static readonly TimeSpan RunInterval = TimeSpan.FromHours(20);

    /// <summary>The wait after a run that could not finish because Main did not answer, and after a refused run.</summary>
    internal static readonly TimeSpan RetryInterval = TimeSpan.FromHours(1);

    /// <summary>A pause longer than this makes every near moment move (D5).</summary>
    internal static readonly TimeSpan PauseThreshold = TimeSpan.FromDays(3);

    /// <summary>After a long pause no moment stays nearer than this.</summary>
    internal static readonly TimeSpan MinimumNotice = TimeSpan.FromDays(2);

    /// <summary>How many accounts without a moment one run looks at.</summary>
    internal const int GiveMomentLimit = 50;

    /// <summary>A link issued within this time keeps the account out of this run (D6).</summary>
    internal static readonly TimeSpan FreshLinkWindow = TimeSpan.FromHours(1);

    /// <summary>The longest one run lasts.</summary>
    internal static readonly TimeSpan RunLimit = TimeSpan.FromMinutes(4);

    /// <summary>How often the first question of a run is tried.</summary>
    internal const int FirstQuestionTries = 3;

    /// <summary>The wait between the tries of the first question.</summary>
    internal static readonly TimeSpan FirstQuestionGap = TimeSpan.FromSeconds(20);

    /// <summary>The shortest wait the worker accepts between two passes (a claim that fails must not spin).</summary>
    internal static readonly TimeSpan MinimumWait = TimeSpan.FromMinutes(1);

    /// <summary>Runs one pass and returns how long the worker should wait before the next.</summary>
    public async Task<TimeSpan> RunAsync(CancellationToken cancellationToken)
    {
        var settings = options.Value;

        // Step 1: switched off means no call to any port.
        if (settings.Mode == UnverifiedRemovalMode.Off)
        {
            return RunInterval;
        }

        var started = time.GetUtcNow();

        // Step 2: two clocks that disagree decide nothing.
        var databaseNow = await store.GetDatabaseTimeAsync(cancellationToken);
        var difference = (databaseNow - started).Duration();
        if (difference > MaxClockDifference)
        {
            UnverifiedRemovalLog.ClocksDiffer(logger, (long)difference.TotalSeconds);
            return RetryInterval;
        }

        // Step 3: claim the run.
        var claim = await ClaimAsync(started, cancellationToken);
        if (!claim.Claimed)
        {
            UnverifiedRemovalLog.NotDue(logger);
            return claim.NextRunAt is { } next ? Max(next - started, MinimumWait) : RetryInterval;
        }

        var counts = new RunCounts();
        var asked = new QuestionState();

        var wait = await GiveMomentsAsync(settings, started, counts, asked, cancellationToken)
            ?? await CountAndRemoveAsync(settings, started, counts, asked, cancellationToken);

        Finish(settings, started, counts);
        return wait;
    }

    private async Task<(bool Claimed, DateTimeOffset? NextRunAt)> ClaimAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        var claimed = false;
        DateTimeOffset? nextRunAt = null;

        await transactions.RunAsync(
            async token =>
            {
                claimed = false;
                nextRunAt = null;

                var state = await store.LockRunStateAsync(token);
                if (state is null)
                {
                    // The single row is missing: nothing can be claimed, so nothing runs.
                    return false;
                }

                if (state.NextRunAt is { } next && next > now)
                {
                    nextRunAt = next;
                    return false;
                }

                if (state.LastRunAt is { } last && now - last > PauseThreshold)
                {
                    await store.ShiftMomentsAsync(now + MinimumNotice, token);
                }

                await store.ClearStaffMomentsAsync(token);
                await store.SetRunAsync(now, now + RunInterval, token);
                claimed = true;
                return true;
            },
            cancellationToken);

        return (claimed, nextRunAt);
    }

    /// <summary>Step 4. Returns the wait when the run must end here (Main gave no answer), else <see langword="null"/>.</summary>
    private async Task<TimeSpan?> GiveMomentsAsync(
        UnverifiedRemovalOptions settings, DateTimeOffset started, RunCounts counts, QuestionState asked, CancellationToken cancellationToken)
    {
        var candidates = (await store.ListWithoutMomentAsync(GiveMomentLimit, cancellationToken)).Take(GiveMomentLimit).ToList();
        foreach (var userId in candidates)
        {
            if (RunLimitReached(started))
            {
                break;
            }

            try
            {
                var answer = await AskAsync(userId, asked, cancellationToken);
                if (answer is null)
                {
                    return await EndBecauseMainIsSilentAsync(cancellationToken);
                }

                switch (answer.Kind)
                {
                    case RemovalAnswerKind.Unused:
                        if (await store.SetMomentAsync(userId, time.GetUtcNow() + settings.Period, cancellationToken))
                        {
                            counts.GivenMoment++;
                        }

                        break;

                    case RemovalAnswerKind.Keep:
                        await store.MarkKeptAsync(userId, cancellationToken);
                        CountKept(counts, answer.Reason);
                        break;

                    default:
                        counts.KeptUnclear++;
                        metrics.Kept(UnverifiedRemovalMetrics.Unclear);
                        break;
                }
            }
            catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
            {
                CountFailed(counts, "give-moment", exception);
            }
        }

        return null;
    }

    /// <summary>Steps 5 and 6. Returns the wait.</summary>
    private async Task<TimeSpan> CountAndRemoveAsync(
        UnverifiedRemovalOptions settings, DateTimeOffset started, RunCounts counts, QuestionState asked, CancellationToken cancellationToken)
    {
        // Step 5: more due accounts than the safety limit is not a cleaning, it is a reason to look.
        counts.Due = await store.CountDueAsync(time.GetUtcNow(), cancellationToken);
        metrics.SetDue(counts.Due);
        if (counts.Due > settings.StopAbove)
        {
            UnverifiedRemovalLog.StoppedByCount(logger, counts.Due, settings.StopAbove);
            return RunInterval;
        }

        if (settings.Mode != UnverifiedRemovalMode.Remove)
        {
            return RunInterval;
        }

        // Step 6.
        var due = (await store.ListDueAsync(time.GetUtcNow(), settings.MaxPerRun, cancellationToken)).Take(settings.MaxPerRun).ToList();
        foreach (var userId in due)
        {
            if (RunLimitReached(started))
            {
                break;
            }

            try
            {
                if (await store.HasFreshLinkAsync(userId, time.GetUtcNow() - FreshLinkWindow, cancellationToken))
                {
                    counts.KeptFreshLink++;
                    metrics.Kept(UnverifiedRemovalMetrics.FreshLink);
                    continue;
                }

                var answer = await AskAsync(userId, asked, cancellationToken);
                if (answer is null)
                {
                    return await EndBecauseMainIsSilentAsync(cancellationToken);
                }

                switch (answer.Kind)
                {
                    case RemovalAnswerKind.Unused:
                        await EraseAsync(userId, counts, cancellationToken);
                        break;

                    case RemovalAnswerKind.Keep:
                        await store.MarkKeptAsync(userId, cancellationToken);
                        CountKept(counts, answer.Reason);
                        break;

                    default:
                        counts.KeptUnclear++;
                        metrics.Kept(UnverifiedRemovalMetrics.Unclear);
                        break;
                }
            }
            catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
            {
                CountFailed(counts, "remove", exception);
            }
        }

        return RunInterval;
    }

    private async Task EraseAsync(Guid userId, RunCounts counts, CancellationToken cancellationToken)
    {
        switch (await eraser.EraseAsync(userId, cancellationToken))
        {
            case UnverifiedErasureOutcome.Erased:
                counts.Removed++;
                metrics.Removed();
                break;

            case UnverifiedErasureOutcome.Changed:
                counts.KeptChanged++;
                metrics.Kept(UnverifiedRemovalMetrics.Changed);
                break;

            case UnverifiedErasureOutcome.AlreadyGone:
                counts.KeptChanged++;
                metrics.Kept(UnverifiedRemovalMetrics.AlreadyGone);
                break;

            default:
                counts.KeptChanged++;
                metrics.Kept(UnverifiedRemovalMetrics.Busy);
                break;
        }
    }

    /// <summary>
    /// Asks Main. The first question of a run is tried up to three times, 20 seconds apart (a sleeping Main wakes up); the others once. Returns
    /// <see langword="null"/> only when the first question never got a clear answer: the run must end.
    /// </summary>
    private async Task<RemovalCheckAnswer?> AskAsync(Guid userId, QuestionState asked, CancellationToken cancellationToken)
    {
        if (asked.AnyAnswered)
        {
            return await main.CheckAsync(userId, cancellationToken);
        }

        for (var attempt = 1; attempt <= FirstQuestionTries; attempt++)
        {
            var answer = await main.CheckAsync(userId, cancellationToken);
            if (answer.Kind != RemovalAnswerKind.Unclear)
            {
                asked.AnyAnswered = true;
                return answer;
            }

            if (attempt < FirstQuestionTries)
            {
                await Task.Delay(FirstQuestionGap, time, cancellationToken);
            }
        }

        return null;
    }

    private async Task<TimeSpan> EndBecauseMainIsSilentAsync(CancellationToken cancellationToken)
    {
        UnverifiedRemovalLog.MainNotAvailable(logger);
        await store.SetNextRunAsync(time.GetUtcNow() + RetryInterval, cancellationToken);
        return RetryInterval;
    }

    private bool RunLimitReached(DateTimeOffset started) => time.GetUtcNow() - started >= RunLimit;

    private void CountKept(RunCounts counts, RemovalKeepReason reason)
    {
        switch (reason)
        {
            case RemovalKeepReason.Listing:
                counts.KeptListing++;
                metrics.Kept(UnverifiedRemovalMetrics.Listing);
                break;

            case RemovalKeepReason.ContactRequest:
                counts.KeptContactRequest++;
                metrics.Kept(UnverifiedRemovalMetrics.ContactRequest);
                break;

            default:
                counts.KeptVerifiedInMain++;
                metrics.Kept(UnverifiedRemovalMetrics.VerifiedInMain);
                break;
        }
    }

    private void CountFailed(RunCounts counts, string stage, Exception exception)
    {
        counts.Failed++;
        metrics.Failed();
        UnverifiedRemovalLog.Failed(logger, stage, exception.GetType().Name);
    }

    private void Finish(UnverifiedRemovalOptions settings, DateTimeOffset started, RunCounts counts)
    {
        var durationMs = (long)(time.GetUtcNow() - started).TotalMilliseconds;
        UnverifiedRemovalLog.RunFinished(
            logger, settings.Mode, counts.GivenMoment, counts.Due, counts.Removed, counts.KeptListing, counts.KeptContactRequest, counts.KeptVerifiedInMain,
            counts.KeptChanged, counts.KeptFreshLink, counts.KeptUnclear, counts.Failed, durationMs);
    }

    private static TimeSpan Max(TimeSpan left, TimeSpan right) => left > right ? left : right;

    private sealed class RunCounts
    {
        public int GivenMoment { get; set; }

        public int Due { get; set; }

        public int Removed { get; set; }

        public int KeptListing { get; set; }

        public int KeptContactRequest { get; set; }

        public int KeptVerifiedInMain { get; set; }

        public int KeptChanged { get; set; }

        public int KeptFreshLink { get; set; }

        public int KeptUnclear { get; set; }

        public int Failed { get; set; }
    }

    private sealed class QuestionState
    {
        /// <summary>Main gave a clear answer once in this run, so the first-question tries are over.</summary>
        public bool AnyAnswered { get; set; }
    }
}
