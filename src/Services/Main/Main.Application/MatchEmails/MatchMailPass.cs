using Main.Application.Abstractions;
using Main.Application.Observability;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Main.Application.MatchEmails;

/// <summary>
/// One pass of the match-mail planner (FEAT-025, ADR-0037): chip sweep (at start-up and after a chip-bearing save), then the AI results scan, then the
/// queue pass. The first pass after a deployment only records the baseline (every pair that already exists is skipped, BR-11) and queues nothing. A pass that
/// finds nothing new - no signal, no changed document, no limit that lifted - ends before it opens the database: the document listing is Blob Storage only.
/// </summary>
internal sealed class MatchMailPass(
    IMatchNoticeStore store,
    ChipNoticeSweep chipSweep,
    AiResultsNoticeScan resultsScan,
    NoticeQueuePass queuePass,
    MatchMailState state,
    IUnitOfWork unitOfWork,
    TimeProvider time,
    IOptions<MatchEmailOptions> options,
    MainMetrics metrics,
    ILogger<MatchMailPass> logger) : IMatchMailPass
{
    public async Task RunPassAsync(bool chipSignalled, CancellationToken cancellationToken)
    {
        var settings = options.Value;
        if (!settings.Enabled)
        {
            return;
        }

        var now = time.GetUtcNow();
        if (!state.Initialised)
        {
            var cursor = await store.GetCursorAsync(cancellationToken);
            state.Baselined = cursor is not null;
            state.Watermark = cursor?.ResultsWatermark ?? DateTimeOffset.MinValue;
            state.Initialised = true;
        }

        if (!state.Baselined)
        {
            await RecordBaselineAsync(now, cancellationToken);
            return;
        }

        var created = 0;
        if (chipSignalled || state.ChipSweepDue)
        {
            var chip = await chipSweep.RunAsync(baseline: false, cancellationToken);
            state.ChipSweepDue = false;
            created += chip.Pending;
        }

        var scan = await resultsScan.RunAsync(baseline: false, cancellationToken);
        created += scan.Detected.Pending;

        // New notices make the queue pass due until a queue pass succeeds (a failure leaves it due for the retry).
        state.QueueDue |= created > 0 || chipSignalled;
        var queueDue = state.QueueDue || (state.QueueWake is { } wake && wake <= now);
        var queued = QueuePassResult.Nothing;
        if (queueDue)
        {
            queued = await queuePass.RunAsync(cancellationToken);
            state.QueueDue = false;
            state.QueueWake = queued.NextWake;
        }

        if (scan.Documents > 0 || created > 0 || queueDue && (queued.Queued > 0 || queued.Skipped > 0 || queued.Carried > 0))
        {
            MainLog.MatchPassDone(logger, scan.Documents, created, queued.Queued, queued.Skipped, queued.Carried);
        }

        if (scan.Failed)
        {
            throw new InvalidOperationException("The result documents could not be listed.");
        }
    }

    /// <summary>Records everything that exists now as skipped (baseline) and creates the cursor; nothing is mailed.</summary>
    private async Task RecordBaselineAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        var chip = await chipSweep.RunAsync(baseline: true, cancellationToken);
        var scan = await resultsScan.RunAsync(baseline: true, cancellationToken);
        if (scan.Failed)
        {
            throw new InvalidOperationException("The result documents could not be listed.");
        }

        var watermark = state.Watermark > DateTimeOffset.MinValue ? state.Watermark : now - options.Value.WatermarkOverlap;
        await unitOfWork.RunAsync(
            async token =>
            {
                if (!await unitOfWork.AcquireMatchMailLockAsync(token))
                {
                    throw new TimeoutException("The match mail lock was not granted.");
                }

                await store.SetCursorAsync(watermark, now, token);
                await unitOfWork.SaveChangesAsync(token);
                return true;
            },
            cancellationToken);

        state.Watermark = watermark;
        state.Baselined = true;
        state.ChipSweepDue = false;
        state.QueueDue = false;
        var count = chip.Skipped + scan.Detected.Skipped;
        metrics.MatchNotice("baseline", "skipped", "baseline", count);
        MainLog.MatchBaselineRecorded(logger, count);
    }
}
