using Main.Application.Abstractions;
using Main.Application.Observability;
using Main.Domain.Listings;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Main.Application.Listings.ChipMatching;

/// <summary>
/// Tells the counterparts of a listing that lost its chip match (closed, removed, deleted, chip changed or cleared, or dismissed) to
/// publish a newer state document (ADR-0027, no push on gain). Runs inside the caller's transaction, before it is saved: an outbox row and a
/// signal bump per counterpart. The chip is only used as a query key and is never logged or counted.
/// </summary>
public sealed class ChipFanOut(
    IChipMatchQueries queries,
    IOutbox outbox,
    IAiSignals signals,
    IOptions<ChipMatchingOptions> options,
    MainMetrics metrics,
    ILogger<ChipFanOut> logger)
{
    /// <summary>The listing <paramref name="listingId"/> (type <paramref name="type"/>, author <paramref name="authorId"/>) lost the role of counterpart for the chip <paramref name="chipBefore"/>.</summary>
    public async Task OnLossAsync(Guid listingId, ListingType type, Guid authorId, string? chipBefore, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var limits = options.Value;
        var key = ChipNumber.MatchKeyOf(chipBefore, limits.MinKeyLength);
        if (key is null)
        {
            return;
        }

        var counterpartType = type == ListingType.Lost ? ListingType.Found : ListingType.Lost;
        var ids = await queries.GetFanOutIdsAsync(key, counterpartType, authorId, limits.FanOutCap + 1, cancellationToken);

        if (ids.Count > limits.FanOutCap)
        {
            MainLog.ChipFanOutCapped(logger, limits.FanOutCap);
            ids = [.. ids.Take(limits.FanOutCap)];
        }

        foreach (var id in ids)
        {
            outbox.AddListingStateChanged(id, now);
            await signals.BumpAsync(id, now, cancellationToken);
        }

        if (ids.Count > 0)
        {
            metrics.ChipFanOut(ids.Count);
            MainLog.ChipFanOutDone(logger, listingId, ids.Count);
        }
    }

    /// <summary>The author of <paramref name="ownListingId"/> dismissed a live chip match: the own listing may have to resume analysis.</summary>
    public async Task OnDismissedAsync(Guid ownListingId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        outbox.AddListingStateChanged(ownListingId, now);
        await signals.BumpAsync(ownListingId, now, cancellationToken);
        metrics.ChipFanOut(1);
    }
}
