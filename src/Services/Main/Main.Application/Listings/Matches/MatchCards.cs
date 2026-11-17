using Main.Application.Abstractions;
using Main.Application.Listings.ChipMatching;
using Main.Application.Results;
using Main.Domain;
using Main.Domain.Listings;

namespace Main.Application.Listings.Matches;

/// <summary>The shared parts of the matches handlers: the owner check and the mapping of chip rows to cards.</summary>
internal static class MatchCards
{
    /// <summary>The own listing as the matches endpoints need it, or the failure to return (404 for unknown, deleted and foreign alike; 409 when not Active).</summary>
    public static async Task<(PublicListingRow? Row, OperationResult<T>? Failure)> OwnActiveListingAsync<T>(
        IListingQueries queries,
        Guid userId,
        Guid listingId,
        CancellationToken cancellationToken)
    {
        var row = await queries.GetPublicAsync(listingId, cancellationToken);
        if (row is null || row.IsDeleted || row.AuthorId != userId)
        {
            return (null, OperationResult<T>.NotFound(ResultCodes.ListingNotFound));
        }

        return row.Status == ListingStatus.Active
            ? (row, null)
            : (null, OperationResult<T>.Conflict(DomainErrorCodes.ListingNotActive));
    }

    /// <summary>A chip match: 100 percent, the reason <c>SameMicrochip</c>, the band from the two public points.</summary>
    public static MatchCardView ChipCard(ChipCounterpartRow row, PublicListingRow own) => new(
        row.Id,
        MatchKind.Chip,
        row.Title,
        row.Type,
        row.Species,
        row.OccurredOn,
        row.AreaText,
        row.FirstPhotoId,
        ScorePercent: 100,
        DistanceBands.Of(own.PublicLatitude, own.PublicLongitude, row.PublicLatitude, row.PublicLongitude),
        DaysApart(own.OccurredOn, row.OccurredOn),
        [MatchReasons.SameMicrochip]);

    public static int DaysApart(DateOnly a, DateOnly b) => Math.Abs(a.DayNumber - b.DayNumber);
}
