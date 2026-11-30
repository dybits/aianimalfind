using Main.Application.Abstractions;
using Main.Application.Email;
using Main.Application.Observability;
using Main.Domain.Email;
using Main.Domain.MatchNotices;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Main.Application.MatchEmails;

/// <summary>What one queue pass did.</summary>
/// <param name="Queued">Notices moved to the outbox.</param>
/// <param name="Skipped">Notices skipped for good.</param>
/// <param name="Carried">Notices that stay pending over a limit (or until the address is verified).</param>
/// <param name="NextWake">When a limit lifts and the pass has something to do on its own, or <see langword="null"/>.</param>
public sealed record QueuePassResult(int Queued, int Skipped, int Carried, DateTimeOffset? NextWake)
{
    public static QueuePassResult Nothing { get; } = new(0, 0, 0, null);
}

/// <summary>
/// Turns pending notices into outbox rows (FEAT-025), in one transaction under an application lock. Chip notices first, then AI notices, oldest first. Per candidate, in order:
/// older than the carry age is skipped (expired); not eligible, erased, (AI) opted out, dismissed or chip-held is skipped; (AI) no longer strong is skipped;
/// an unverified address holds the notice; the hourly limit over both sources (<see cref="MatchEmailOptions.MaxMatchMailsQueuedPerHour"/>) and (AI only) the
/// per-recipient daily cap of the UTC day leave it pending. A chip notice ignores the daily cap and the opt-out. Eligibility is asked again here and at send time.
/// </summary>
internal sealed class NoticeQueuePass(
    IMatchNoticeStore store,
    IMatchEligibilityQueries queries,
    IUnitOfWork unitOfWork,
    IEmailOutboxWriter outbox,
    IEmailDispatchSignal dispatchSignal,
    TimeProvider time,
    IOptions<MatchEmailOptions> options,
    MainMetrics metrics,
    ILogger<NoticeQueuePass> logger)
{
    /// <summary>The most pending notices of one source looked at in one pass.</summary>
    internal const int MaxPerSource = 100;

    private static readonly TimeSpan _hour = TimeSpan.FromHours(1);

    public async Task<QueuePassResult> RunAsync(CancellationToken cancellationToken)
    {
        var settings = options.Value;
        var result = QueuePassResult.Nothing;
        (int Count, DateTimeOffset? Oldest) summary = (0, null);

        await unitOfWork.RunAsync(
            async token =>
            {
                result = QueuePassResult.Nothing;
                if (!await unitOfWork.AcquireMatchMailLockAsync(token))
                {
                    throw new TimeoutException("The match mail lock was not granted.");
                }

                var now = time.GetUtcNow();
                var pending = new List<MatchNotice>();
                pending.AddRange(await store.GetPendingAsync(MatchNoticeSource.Chip, MaxPerSource, token));
                pending.AddRange(await store.GetPendingAsync(MatchNoticeSource.Ai, MaxPerSource, token));
                if (pending.Count == 0)
                {
                    summary = (0, null);
                    return false;
                }

                var facts = (await queries.GetFactsAsync([.. pending.Select(notice => new PairKey(notice.ListingId, notice.CounterpartListingId))], token))
                    .ToDictionary(item => item.Pair);
                var queuedTimes = await store.GetQueuedTimesAsync(now - _hour, token);
                var hourly = queuedTimes.Count;
                var dayStart = MatchNoticeRules.UtcDayStart(now);
                var today = new Dictionary<Guid, int>();
                var carriedBy = new Dictionary<Guid, int>();
                int queued = 0, skipped = 0, carried = 0;
                var queuedNow = new List<DateTimeOffset>(queuedTimes);
                var hourlyBlocked = false;
                var dailyBlocked = false;

                foreach (var notice in pending)
                {
                    var source = notice.Source;
                    var sourceCode = MatchNoticeEligibility.CodeOf(source);

                    var skip = SkipReasonOf(notice, facts, now, settings);
                    if (skip is { } reason)
                    {
                        notice.Skip(reason, now);
                        skipped++;
                        var code = MatchNoticeEligibility.CodeOf(reason);
                        metrics.MatchNotice(sourceCode, "skipped", code);
                        MainLog.MatchNoticeSkipped(logger, notice.ListingId, notice.CounterpartListingId, sourceCode, code);
                        continue;
                    }

                    if (!facts.TryGetValue(new PairKey(notice.ListingId, notice.CounterpartListingId), out var pair) || !pair.RecipientVerified)
                    {
                        Carry(notice, carriedBy, ref carried, sourceCode);
                        continue;
                    }

                    if (hourly >= settings.MaxMatchMailsQueuedPerHour)
                    {
                        hourlyBlocked = true;
                        Carry(notice, carriedBy, ref carried, sourceCode);
                        continue;
                    }

                    if (source == MatchNoticeSource.Ai)
                    {
                        if (!today.TryGetValue(notice.RecipientUserId, out var already))
                        {
                            already = await store.CountQueuedAsync(notice.RecipientUserId, MatchNoticeSource.Ai, dayStart, token);
                        }

                        if (already >= settings.AiDailyCapPerRecipient)
                        {
                            today[notice.RecipientUserId] = already;
                            dailyBlocked = true;
                            Carry(notice, carriedBy, ref carried, sourceCode);
                            continue;
                        }

                        today[notice.RecipientUserId] = already + 1;
                    }

                    notice.Queue(now);
                    outbox.QueueMatch(source == MatchNoticeSource.Chip ? EmailKind.MatchChip : EmailKind.MatchAi, notice.Id, notice.RecipientUserId, now);
                    hourly++;
                    queued++;
                    queuedNow.Add(now);
                    metrics.MatchNotice(sourceCode, "queued");
                    if (source == MatchNoticeSource.Chip)
                    {
                        MainLog.ChipMatchMailQueued(logger, notice.ListingId, notice.CounterpartListingId);
                    }
                }

                await unitOfWork.SaveChangesAsync(token);
                summary = await store.GetPendingSummaryAsync(token);

                DateTimeOffset? wake = null;
                if (hourlyBlocked && queuedNow.Count > 0)
                {
                    wake = queuedNow.Min() + _hour;
                }

                if (dailyBlocked)
                {
                    var midnight = MatchNoticeRules.NextUtcDayStart(now);
                    wake = wake is { } earlier && earlier < midnight ? earlier : midnight;
                }

                foreach (var (user, count) in carriedBy)
                {
                    MainLog.MatchNoticesCarried(logger, user, count);
                }

                result = new QueuePassResult(queued, skipped, carried, wake);
                return true;
            },
            cancellationToken);

        var oldestAge = summary.Oldest is { } oldest ? time.GetUtcNow() - oldest : TimeSpan.Zero;
        metrics.SetMatchNoticesPending(summary.Count, oldestAge > TimeSpan.Zero ? oldestAge : TimeSpan.Zero);

        if (result.Queued > 0)
        {
            dispatchSignal.Notify();
        }

        return result;
    }

    private static MatchSkipReason? SkipReasonOf(MatchNotice notice, Dictionary<PairKey, PairFacts> facts, DateTimeOffset now, MatchEmailOptions settings)
    {
        if (MatchNoticeRules.IsExpired(notice.DetectedAt, now, settings.CarryMaxAgeDays))
        {
            return MatchSkipReason.Expired;
        }

        if (!facts.TryGetValue(new PairKey(notice.ListingId, notice.CounterpartListingId), out var pair))
        {
            return MatchSkipReason.NotEligible;
        }

        if (MatchNoticeEligibility.Evaluate(notice.Source, pair).SkipReason is { } reason)
        {
            return reason;
        }

        return notice.Source == MatchNoticeSource.Ai && (notice.ScorePercent is not { } percent || !MatchNoticeRules.IsStrong(percent, settings.StrongScorePercent))
            ? MatchSkipReason.NoLongerStrong
            : null;
    }

    private void Carry(MatchNotice notice, Dictionary<Guid, int> carriedBy, ref int carried, string sourceCode)
    {
        carried++;
        carriedBy[notice.RecipientUserId] = carriedBy.GetValueOrDefault(notice.RecipientUserId) + 1;
        metrics.MatchNotice(sourceCode, "carried");
    }
}
