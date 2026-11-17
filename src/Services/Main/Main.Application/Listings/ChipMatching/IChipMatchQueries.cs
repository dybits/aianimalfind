using Main.Domain.Listings;

namespace Main.Application.Listings.ChipMatching;

/// <summary>
/// A counterpart that shares a chip: the public columns of the listing and the first photo only. There is no chip member on purpose:
/// no chip number ever crosses this port (FEAT-017 US-7).
/// </summary>
public sealed record ChipCounterpartRow(
    Guid Id,
    string Title,
    ListingType Type,
    Species Species,
    DateOnly OccurredOn,
    string AreaText,
    double PublicLatitude,
    double PublicLongitude,
    Guid? FirstPhotoId,
    DateTimeOffset? ChipMatchSince);

/// <summary>The rows of a chip lookup; <see cref="HasMore"/> is true when more counterparts exist than were asked for.</summary>
public sealed record ChipCounterpartRows(IReadOnlyList<ChipCounterpartRow> Items, bool HasMore)
{
    public static ChipCounterpartRows Empty { get; } = new([], false);
}

/// <summary>
/// The chip match queries (ADR-0027): a chip match is a live query, not stored pairs. Every method is a single index seek on
/// <c>IX_Listings_ChipMatch</c>. No method takes a chip number from a caller except the ones that start from the author's own just-saved
/// listing, and none returns one.
/// </summary>
public interface IChipMatchQueries
{
    /// <summary>
    /// The redirect decision after create or edit: Active, not deleted counterparts of the opposite type, another author, same key, newest first.
    /// There is no dismissal filter (a new chip has none).
    /// </summary>
    Task<ChipCounterpartRows> FindForRedirectAsync(Guid selfId, ListingType selfType, Guid authorId, string key, int take, CancellationToken cancellationToken);

    /// <summary>The live chip matches of an existing listing (its own chip is read inside the query), without the ones its author dismissed.</summary>
    Task<ChipCounterpartRows> FindForListingAsync(Guid selfId, int take, CancellationToken cancellationToken);

    /// <summary>True while the listing has a live, not dismissed chip match (the hold check).</summary>
    Task<bool> HasLiveChipMatchAsync(Guid selfId, CancellationToken cancellationToken);

    /// <summary>How many live chip matches the listing has beyond the first <paramref name="take"/> (the "and N more" number).</summary>
    Task<int> CountMoreAsync(Guid selfId, int take, CancellationToken cancellationToken);

    /// <summary>True when <paramref name="counterpartId"/> is a live, not dismissed chip match of the listing.</summary>
    Task<bool> IsLiveChipMatchAsync(Guid selfId, Guid counterpartId, CancellationToken cancellationToken);

    /// <summary>The ids of the listings that lose a counterpart when a listing with <paramref name="key"/> goes away: Active, same key, <paramref name="counterpartType"/>, not by <paramref name="excludeAuthorId"/>.</summary>
    Task<IReadOnlyList<Guid>> GetFanOutIdsAsync(string key, ListingType counterpartType, Guid excludeAuthorId, int take, CancellationToken cancellationToken);
}
