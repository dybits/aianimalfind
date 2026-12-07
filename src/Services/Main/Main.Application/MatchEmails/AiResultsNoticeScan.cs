using Main.Application.Abstractions;
using Main.Application.Listings.Matches;
using Main.Application.Observability;
using Main.Domain.MatchNotices;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Main.Application.MatchEmails;

/// <summary>What one scan did.</summary>
/// <param name="Documents">Result documents read.</param>
/// <param name="Detected">What recording the strong pairs did.</param>
/// <param name="Failed">True when the listing of the documents failed (the pass is retried).</param>
public sealed record ScanResult(int Documents, DetectResult Detected, bool Failed)
{
    public static ScanResult Nothing { get; } = new(0, DetectResult.None, false);
}

/// <summary>
/// Reads the AI result documents that changed since the watermark (oldest first, at most <see cref="MatchEmailOptions.MaxDocumentsPerPass"/> per pass)
/// and turns their strong pairs (whole shown percentage at or above <see cref="MatchEmailOptions.StrongScorePercent"/>, the FEAT-022 rounding) into
/// pending notices for both authors (FEAT-025 US-2). A pending notice whose pair is no longer strong in the listing's own document lapses; the shown
/// percentage of a still strong one is refreshed. The counterpart is re-checked against Main's own listings (opposite type, other author, Active) by the
/// eligibility rules, never trusted from the document. In baseline mode (no cursor yet) every strong pair is recorded as skipped and nothing is queued (BR-11);
/// the same holds for a document flagged <c>recomputed</c> (FEAT-032), except that the scan cursor and the lapse of pending notices work as in a normal pass.
/// </summary>
internal sealed class AiResultsNoticeScan(
    IAiResultsChangeFeed feed,
    IAiResultsReader reader,
    IMatchNoticeStore store,
    NoticeDetector detector,
    IUnitOfWork unitOfWork,
    MatchMailState state,
    TimeProvider time,
    IOptions<MatchEmailOptions> options,
    MainMetrics metrics,
    ILogger<AiResultsNoticeScan> logger)
{
    /// <summary>The most pages one scan lists (a guard against a listing that never ends).</summary>
    internal const int MaxBatches = 100;

    public async Task<ScanResult> RunAsync(bool baseline, CancellationToken cancellationToken)
    {
        var settings = options.Value;
        var total = ScanResult.Nothing;
        var since = baseline ? DateTimeOffset.MinValue : Before(state.Watermark, settings.WatermarkOverlap);

        for (var batch = 0; batch < MaxBatches; batch++)
        {
            var changed = await feed.ListChangedAsync(since, settings.MaxDocumentsPerPass, cancellationToken);
            if (changed is null)
            {
                MainLog.MatchScanFailed(logger, "list");
                metrics.MatchResultScanned("list-failed");
                return total with { Failed = true };
            }

            var fresh = changed.Where(item => !state.WasSeen(item.ListingId, item.LastModified)).ToList();
            if (fresh.Count > 0)
            {
                var (documents, retry) = await ReadAsync(fresh, cancellationToken);

                // A document that could not be read is tried again at the next poll (a transient storage error must not lose its pairs): it is not marked as
                // read and the watermark stays before it - but only for RetryUnreadableFor, so a document that is broken for good cannot pin the watermark.
                var settled = fresh.Where(item => !retry.Contains(item.ListingId)).ToList();
                var newest = settled.Count == 0 ? state.Watermark : settled.Max(item => item.LastModified);
                if (retry.Count > 0)
                {
                    var earliest = fresh.Where(item => retry.Contains(item.ListingId)).Min(item => item.LastModified);
                    var cap = earliest - TimeSpan.FromTicks(1);
                    newest = newest > cap ? cap : newest;
                }

                var detected = await RecordAsync(documents, baseline ? newest : (newest > state.Watermark ? newest : state.Watermark), baseline, cancellationToken);
                foreach (var item in settled)
                {
                    state.MarkSeen(item.ListingId, item.LastModified);
                }

                total = total with { Documents = total.Documents + documents.Count, Detected = total.Detected.Plus(detected) };
                state.Watermark = newest > state.Watermark ? newest : state.Watermark;
            }

            // A full page of documents that were all read before only moves on to the next page; a page with new documents ends a normal pass (the rest follows at the next poll).
            if (changed.Count < settings.MaxDocumentsPerPass || (!baseline && fresh.Count > 0))
            {
                break;
            }

            since = changed[^1].LastModified;
        }

        state.Prune(Before(state.Watermark, settings.WatermarkOverlap + TimeSpan.FromMinutes(1)));
        return total;
    }

    /// <summary>The time <paramref name="span"/> before <paramref name="time"/>, never before the earliest time.</summary>
    internal static DateTimeOffset Before(DateTimeOffset time, TimeSpan span) =>
        time - DateTimeOffset.MinValue <= span ? DateTimeOffset.MinValue : time - span;

    /// <summary>How long an unreadable document is tried again before the scan moves on without it.</summary>
    internal static readonly TimeSpan RetryUnreadableFor = TimeSpan.FromHours(1);

    private async Task<(List<(Guid ListingId, AiMatchesDocument Document)> Documents, HashSet<Guid> Retry)> ReadAsync(IReadOnlyList<ChangedResult> changed, CancellationToken cancellationToken)
    {
        var documents = new List<(Guid, AiMatchesDocument)>();
        var retry = new HashSet<Guid>();
        var now = time.GetUtcNow();
        foreach (var item in changed)
        {
            var read = await reader.ReadMatchesAsync(item.ListingId, cancellationToken);
            switch (read.Status)
            {
                case AiResultsStatus.Read when read.Document is not null:
                    metrics.MatchResultScanned("ok");
                    documents.Add((item.ListingId, read.Document));
                    break;
                case AiResultsStatus.Unreadable:
                    metrics.MatchResultScanned("unreadable");
                    if (now - item.LastModified < RetryUnreadableFor)
                    {
                        retry.Add(item.ListingId);
                    }

                    break;
                default:
                    break;
            }
        }

        return (documents, retry);
    }

    private async Task<DetectResult> RecordAsync(
        IReadOnlyList<(Guid ListingId, AiMatchesDocument Document)> documents,
        DateTimeOffset newestModified,
        bool baseline,
        CancellationToken cancellationToken)
    {
        var line = options.Value.StrongScorePercent;
        var result = DetectResult.None;

        await unitOfWork.RunAsync(
            async token =>
            {
                result = DetectResult.None;
                if (!await unitOfWork.AcquireMatchMailLockAsync(token))
                {
                    throw new TimeoutException("The match mail lock was not granted.");
                }

                foreach (var (listingId, document) in documents)
                {
                    var strong = document.Matches
                        .Where(match => match.CounterpartListingId != listingId && match.Score is >= 0 and <= 1)
                        .DistinctBy(match => match.CounterpartListingId)
                        .OrderByDescending(match => match.Score)
                        .ThenBy(match => match.CounterpartListingId)
                        .Take(VectorMatches.MaxDocumentEntries)
                        .Select(match => (match.CounterpartListingId, Percent: VectorMatches.PercentOf(match.Score)))
                        .Where(match => MatchNoticeRules.IsStrong(match.Percent, line))
                        .ToDictionary(match => match.CounterpartListingId, match => match.Percent);

                    var found = new List<FoundPair>();
                    foreach (var (counterpart, percent) in strong)
                    {
                        // Only the side of the document is created: the recipient is mailed about a pair that their own matches page lists. The other
                        // side follows from the counterpart's own document, which AiAnalysis writes in the same run.
                        found.Add(new FoundPair(new PairKey(listingId, counterpart), percent));
                    }

                    if (!baseline)
                    {
                        await LapseOrRefreshAsync(listingId, strong, token);
                    }

                    // A document the AI service rewrote only because a scoring or text setting changed (FEAT-032), and a document that does not carry the
                    // scoring fingerprint (an older service, or a sweep for the current settings has not finished), is recorded like the baseline: its strong
                    // pairs become Skipped/baseline and nothing is queued, so neither a recomputation nor a deploy in any order mails a pair on the wrong scale.
                    // Pending notices still lapse (above).
                    result = result.Plus(await detector.RecordAsync(MatchNoticeSource.Ai, found, baseline || document.Recomputed || string.IsNullOrEmpty(document.Scoring), token));

                    // Saved per document: the next document may name the same pair from the other side, and the existence check reads the database.
                    await unitOfWork.SaveChangesAsync(token);
                }

                if (baseline)
                {
                    // The cursor is created only when the whole baseline is done (the caller), so a failed baseline starts over.
                    await unitOfWork.SaveChangesAsync(token);
                    return true;
                }

                await store.SetCursorAsync(newestModified, time.GetUtcNow(), token);
                await unitOfWork.SaveChangesAsync(token);
                return true;
            },
            cancellationToken);

        return result;
    }

    private async Task LapseOrRefreshAsync(Guid listingId, Dictionary<Guid, int> strong, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        foreach (var notice in await store.GetPendingAiForListingAsync(listingId, cancellationToken))
        {
            if (strong.TryGetValue(notice.CounterpartListingId, out var percent))
            {
                notice.UpdateScore(percent);
            }
            else
            {
                notice.Lapse(now);
                metrics.MatchNotice("ai", "lapsed", MatchNoticeEligibility.CodeOf(MatchSkipReason.NoLongerStrong));
            }
        }
    }
}
