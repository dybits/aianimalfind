using Main.Application.Abstractions;
using Main.Application.Listings.ChipMatching;
using Main.Application.Observability;
using Main.Application.Results;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Main.Application.Listings.Matches;

/// <summary>
/// <c>GET /api/moderation/listings/{id}/matches</c> (FEAT-017 US-9): the matches of any listing that is not deleted, for a Moderator or Admin (the
/// endpoint has already confirmed the role with Auth). The same shape as the author's view, but every vector match from the 5 % floor at once (no tiers, best first), no dismissal filter, no "seen" mark and no status
/// restriction. Unknown and deleted listings answer 404. Never carries a chip number.
/// </summary>
public sealed class GetStaffMatchesHandler(
    IListingQueries queries,
    IChipMatchQueries chipQueries,
    IAiResultsReader results,
    IOptions<ChipMatchingOptions> options,
    IOptions<MatchDisplayOptions> display,
    MainMetrics metrics,
    ILogger<GetStaffMatchesHandler> logger)
{
    public async Task<OperationResult<ListingMatchesView>> HandleAsync(Guid listingId, CancellationToken cancellationToken)
    {
        try
        {
            var own = await queries.GetPublicAsync(listingId, cancellationToken);
            if (own is null || own.IsDeleted)
            {
                return OperationResult<ListingMatchesView>.NotFound(ResultCodes.ListingNotFound);
            }

            var take = options.Value.RedirectTake;
            var found = await chipQueries.FindForStaffAsync(listingId, take, cancellationToken);
            var more = found.HasMore ? await chipQueries.CountMoreForStaffAsync(listingId, take, cancellationToken) : 0;
            var hasPhotos = own.Photos.Count > 0;
            var read = hasPhotos
                ? await results.ReadMatchesAsync(listingId, cancellationToken)
                : AiResultsRead.NotFound;
            var state = MatchStateMapper.Map(read.Document?.AnalysisState, found.Items.Count > 0, read.Status != AiResultsStatus.Unreadable, hasPhotos);

            var page = await VectorMatches.BuildAsync(read.Status == AiResultsStatus.Read ? read.Document : null, own, listingId, chipQueries, dismissals: null, found.Items, tier: null, display.Value, cancellationToken);
            metrics.MatchesRequest("staff");
            return OperationResult<ListingMatchesView>.Ok(new ListingMatchesView(
                state,
                read.Status == AiResultsStatus.Read ? read.Document?.Notice : null,
                [.. found.Items.Select(row => MatchCards.ChipCard(row, own))],
                more,
                page.Items,
                page.ShownTier,
                page.HiddenCount,
                page.NextTier));
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            MainLog.DataAccessFailed(logger, exception.GetType().Name);
            return OperationResult<ListingMatchesView>.Unavailable(ResultCodes.DatabaseUnavailable);
        }
    }
}
