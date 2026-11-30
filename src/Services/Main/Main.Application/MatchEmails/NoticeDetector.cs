using Main.Application.Abstractions;
using Main.Application.Observability;
using Main.Domain.MatchNotices;
using Microsoft.Extensions.Logging;

namespace Main.Application.MatchEmails;

/// <summary>A found directed pair with the whole percentage the match card shows (AI) or <see langword="null"/> (chip).</summary>
public readonly record struct FoundPair(PairKey Pair, int? Percent);

/// <summary>What recording found pairs did.</summary>
/// <param name="Pending">Notices stored as pending (they wait for the queue pass).</param>
/// <param name="Skipped">Notices stored as skipped at once (baseline or not eligible).</param>
/// <param name="Unknown">Pairs with a listing that does not exist (nothing is stored).</param>
public sealed record DetectResult(int Pending, int Skipped, int Unknown)
{
    public static DetectResult None { get; } = new(0, 0, 0);

    public DetectResult Plus(DetectResult other) => new(Pending + other.Pending, Skipped + other.Skipped, Unknown + other.Unknown);
}

/// <summary>
/// Records found pairs in the ledger (FEAT-025): a pair that already has a row is left alone (the unique key is the once-ever rule); a new one is judged
/// once - by the baseline (skipped, BR-11) or by the eligibility rules (skipped for good, held, or pending). Runs inside the caller's unit of work.
/// </summary>
internal sealed class NoticeDetector(
    IMatchNoticeStore store,
    IMatchEligibilityQueries queries,
    ISequentialIdGenerator ids,
    TimeProvider time,
    MainMetrics metrics,
    ILogger<NoticeDetector> logger)
{
    public async Task<DetectResult> RecordAsync(MatchNoticeSource source, IReadOnlyCollection<FoundPair> found, bool baseline, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(found);

        var distinct = found.DistinctBy(item => item.Pair).ToList();
        if (distinct.Count == 0)
        {
            return DetectResult.None;
        }

        var existing = await store.GetExistingAsync(source, [.. distinct.Select(item => item.Pair)], cancellationToken);
        var fresh = distinct.Where(item => !existing.Contains(item.Pair)).ToList();
        if (fresh.Count == 0)
        {
            return DetectResult.None;
        }

        var facts = (await queries.GetFactsAsync([.. fresh.Select(item => item.Pair)], cancellationToken)).ToDictionary(item => item.Pair);
        var now = time.GetUtcNow();
        var sourceCode = MatchNoticeEligibility.CodeOf(source);
        int pending = 0, skipped = 0, unknown = 0;

        foreach (var item in fresh)
        {
            if (!facts.TryGetValue(item.Pair, out var pair) || !pair.Known)
            {
                unknown++;
                continue;
            }

            MatchSkipReason? skip = baseline ? MatchSkipReason.Baseline : MatchNoticeEligibility.Evaluate(source, pair).SkipReason;
            if (skip is { } reason)
            {
                store.Add(MatchNotice.DetectedSkipped(ids.NewId(), item.Pair.ListingId, item.Pair.CounterpartListingId, pair.RecipientUserId, source, item.Percent, reason, now));
                var code = MatchNoticeEligibility.CodeOf(reason);
                metrics.MatchNotice(sourceCode, "skipped", code);
                MainLog.MatchNoticeSkipped(logger, item.Pair.ListingId, item.Pair.CounterpartListingId, sourceCode, code);
                skipped++;
            }
            else
            {
                store.Add(MatchNotice.DetectedPending(ids.NewId(), item.Pair.ListingId, item.Pair.CounterpartListingId, pair.RecipientUserId, source, item.Percent, now));
                metrics.MatchNotice(sourceCode, "pending");
                pending++;
            }
        }

        return new DetectResult(pending, skipped, unknown);
    }
}
