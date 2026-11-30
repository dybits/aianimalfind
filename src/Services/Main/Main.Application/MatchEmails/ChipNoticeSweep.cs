using Main.Application.Abstractions;
using Main.Application.Listings.ChipMatching;
using Main.Domain.MatchNotices;
using Microsoft.Extensions.Options;

namespace Main.Application.MatchEmails;

/// <summary>
/// Finds the live chip matches of the listings whose chip match started in the sweep window and records one notice per side (FEAT-025 US-1):
/// for every pair of listings sharing a microchip number (opposite types, different authors) the author of each gets a pending notice, unless the
/// pair already has a row. By decision (Gate 2, Q-B b) there are no chip-specific abuse guards; eligibility only. The chip number never passes
/// through here: the counterparts come from <see cref="IChipMatchQueries"/>, which returns public columns only.
/// </summary>
internal sealed class ChipNoticeSweep(
    IMatchEligibilityQueries queries,
    IChipMatchQueries chipQueries,
    NoticeDetector detector,
    IUnitOfWork unitOfWork,
    TimeProvider time,
    IOptions<MatchEmailOptions> options)
{
    /// <summary>The most chip-bearing listings looked at in one sweep.</summary>
    internal const int MaxSeeds = 200;

    public async Task<DetectResult> RunAsync(bool baseline, CancellationToken cancellationToken)
    {
        var settings = options.Value;
        var since = time.GetUtcNow() - TimeSpan.FromDays(settings.ChipSweepWindowDays);
        var seeds = await queries.GetChipSeedsAsync(since, MaxSeeds, cancellationToken);
        if (seeds.Count == 0)
        {
            return DetectResult.None;
        }

        var found = new List<FoundPair>();
        foreach (var seed in seeds)
        {
            var counterparts = await chipQueries.FindForStaffAsync(seed, settings.MaxChipCounterpartsPerListing, cancellationToken);
            foreach (var counterpart in counterparts.Items)
            {
                found.Add(new FoundPair(new PairKey(seed, counterpart.Id), null));
                found.Add(new FoundPair(new PairKey(counterpart.Id, seed), null));
            }
        }

        if (found.Count == 0)
        {
            return DetectResult.None;
        }

        var result = DetectResult.None;
        await unitOfWork.RunAsync(
            async token =>
            {
                result = DetectResult.None;
                if (!await unitOfWork.AcquireMatchMailLockAsync(token))
                {
                    throw new TimeoutException("The match mail lock was not granted.");
                }

                result = await detector.RecordAsync(MatchNoticeSource.Chip, found, baseline, token);
                await unitOfWork.SaveChangesAsync(token);
                return true;
            },
            cancellationToken);

        return result;
    }
}
