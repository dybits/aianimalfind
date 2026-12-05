using Main.Application.Abstractions;
using Main.Application.ContactRequests;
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

    /// <summary>
    /// Adds the contact state to the cards (FEAT-029) from one read of the confirmations and one of the contact facts; both go through <see cref="MatchContactRules"/>, the rule
    /// the confirm endpoint uses. Nothing is written. Cards that are not asked about (no ids) are returned as they are.
    /// </summary>
    public static async Task<IReadOnlyList<MatchCardView>> WithContactAsync(
        IReadOnlyList<MatchCardView> cards,
        Guid userId,
        Guid listingId,
        IReadOnlyCollection<Guid> allCounterpartIds,
        IMatchConfirmations confirmations,
        IContactRequestQueries queries,
        TimeProvider time,
        ContactRequestsOptions limits,
        CancellationToken cancellationToken)
    {
        if (cards.Count == 0)
        {
            return cards;
        }

        var now = time.GetUtcNow();
        var confirmed = await confirmations.GetManyAsync(listingId, allCounterpartIds, cancellationToken);
        var facts = await queries.GetMatchContactFactsAsync(userId, listingId, allCounterpartIds, now, limits.Cooldown, cancellationToken);

        return [.. cards.Select(card =>
        {
            DateTimeOffset? confirmedAt = confirmed.TryGetValue(card.ListingId, out var at) ? at : null;
            var evaluation = MatchContactRules.Evaluate(confirmedAt, facts.GetValueOrDefault(card.ListingId, MatchContactFacts.None), now, limits.Cooldown);
            return card with { Contact = new MatchContactView(evaluation.State, confirmedAt, evaluation.AvailableAgainAt, evaluation.ReceivedRequestId) };
        })];
    }

    public static int DaysApart(DateOnly a, DateOnly b) => Math.Abs(a.DayNumber - b.DayNumber);
}
