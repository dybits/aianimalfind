using Main.Application.Listings.ChipMatching;
using Main.Domain.Listings;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Main.Infrastructure.Persistence;

/// <summary>
/// The chip match queries (ADR-0027, architecture 5.1). Every builder is one seek on <c>IX_Listings_ChipMatch</c> (equality on the
/// normalised chip and the type) and selects public columns and the first photo only: no chip column, no exact point, no author id. The
/// builders are internal so that unit tests can translate them to SQL text (never executed) and pin their shape.
/// </summary>
internal sealed class EfChipMatchQueries(MainDbContext db, IOptions<ChipMatchingOptions> options) : IChipMatchQueries
{
    public async Task<ChipCounterpartRows> FindForRedirectAsync(Guid selfId, ListingType selfType, Guid authorId, string key, int take, CancellationToken cancellationToken)
    {
        var rows = await RedirectQuery(selfType, authorId, key, take).ToListAsync(cancellationToken);
        return Page(rows, take);
    }

    public async Task<ChipCounterpartRows> FindForListingAsync(Guid selfId, int take, CancellationToken cancellationToken)
    {
        var rows = await ListingQuery(selfId, take).ToListAsync(cancellationToken);
        return Page(rows, take);
    }

    public async Task<IReadOnlyList<ChipCounterpartRow>> FindDismissedForListingAsync(Guid selfId, int take, CancellationToken cancellationToken) =>
        await DismissedQuery(selfId, take).ToListAsync(cancellationToken);

    public Task<bool> HasLiveChipMatchAsync(Guid selfId, CancellationToken cancellationToken) =>
        HoldQuery(selfId).AnyAsync(cancellationToken);

    public async Task<int> CountMoreAsync(Guid selfId, int take, CancellationToken cancellationToken)
    {
        var total = await Counterparts(selfId).CountAsync(cancellationToken);
        return Math.Max(0, total - take);
    }

    public Task<bool> IsLiveChipMatchAsync(Guid selfId, Guid counterpartId, CancellationToken cancellationToken) =>
        Counterparts(selfId).AnyAsync(listing => listing.Id == counterpartId, cancellationToken);

    public async Task<IReadOnlyList<Guid>> GetFanOutIdsAsync(string key, ListingType counterpartType, Guid excludeAuthorId, int take, CancellationToken cancellationToken) =>
        await FanOutQuery(key, counterpartType, excludeAuthorId, take).ToListAsync(cancellationToken);

    public async Task<IReadOnlySet<Guid>> FilterLiveChipMatchesAsync(Guid selfId, IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken)
    {
        if (ids.Count == 0)
        {
            return new HashSet<Guid>();
        }

        var wanted = ids.ToList();
        return (await Counterparts(selfId).Where(l => wanted.Contains(l.Id)).Select(l => l.Id).ToListAsync(cancellationToken)).ToHashSet();
    }

    public async Task<IReadOnlyList<ChipCounterpartRow>> GetCounterpartCardsAsync(IReadOnlyCollection<Guid> ids, ListingType ownType, Guid ownAuthorId, CancellationToken cancellationToken)
    {
        if (ids.Count == 0)
        {
            return [];
        }

        return await CardsQuery(ids, ownType, ownAuthorId).ToListAsync(cancellationToken);
    }

    public async Task<ChipCounterpartRows> FindForStaffAsync(Guid selfId, int take, CancellationToken cancellationToken) =>
        Page(await Rows(Counterparts(selfId, includeDismissed: true), take).ToListAsync(cancellationToken), take);

    public async Task<int> CountMoreForStaffAsync(Guid selfId, int take, CancellationToken cancellationToken) =>
        Math.Max(0, await Counterparts(selfId, includeDismissed: true).CountAsync(cancellationToken) - take);

    /// <summary>The public fields (and the first photo) of the given listings that are Active and not deleted; ordered by id so the answer is stable.</summary>
    internal IQueryable<ChipCounterpartRow> CardsQuery(IReadOnlyCollection<Guid> ids, ListingType ownType, Guid ownAuthorId)
    {
        var wanted = ids.ToList();
        return Project(db.Listings.AsNoTracking().Where(l => wanted.Contains(l.Id) && l.Status == ListingStatus.Active && !l.IsDeleted && l.Type != ownType && l.AuthorId != ownAuthorId).OrderBy(l => l.Id));
    }

    /// <summary>The redirect lookup of a just-saved listing: opposite type, Active, not deleted, another author, same key; no dismissal filter.</summary>
    internal IQueryable<ChipCounterpartRow> RedirectQuery(ListingType selfType, Guid authorId, string key, int take)
    {
        var opposite = Opposite(selfType);
        return Rows(
            db.Listings.AsNoTracking()
                .Where(l => l.ChipNumber == key && l.Type == opposite && l.Status == ListingStatus.Active && !l.IsDeleted && l.AuthorId != authorId),
            take);
    }

    /// <summary>The live chip matches of an existing listing, newest first, without the ones its author dismissed.</summary>
    internal IQueryable<ChipCounterpartRow> ListingQuery(Guid selfId, int take) => Rows(Counterparts(selfId), take);

    /// <summary>The chip matches this listing's author dismissed that are otherwise still live, newest first (FEAT-035). Same filters as the live query, with the dismissal condition turned around.</summary>
    internal IQueryable<ChipCounterpartRow> DismissedQuery(Guid selfId, int take) =>
        Project(Counterparts(selfId, includeDismissed: true)
            .Where(l => db.MatchDismissals.Any(d => d.ListingId == selfId && d.CounterpartListingId == l.Id))
            .OrderByDescending(l => l.ChipMatchSince)
            .ThenBy(l => l.Id)
            .Take(take));

    /// <summary>The hold check: ids only, so the caller only asks whether any row exists.</summary>
    internal IQueryable<Guid> HoldQuery(Guid selfId) => Counterparts(selfId).Select(l => l.Id);

    /// <summary>Ids only of the Active listings that share the key, have the given type and another author.</summary>
    internal IQueryable<Guid> FanOutQuery(string key, ListingType counterpartType, Guid excludeAuthorId, int take) =>
        db.Listings.AsNoTracking()
            .Where(l => l.ChipNumber == key && l.Type == counterpartType && l.Status == ListingStatus.Active && !l.IsDeleted && l.AuthorId != excludeAuthorId)
            .OrderBy(l => l.Id)
            .Select(l => l.Id)
            .Take(take);

    /// <summary>
    /// The live counterparts of a listing: same chip as the listing's own chip (which must have a key), opposite type, Active, not
    /// deleted, another author, not dismissed by this listing's author. The listing's own chip is read inside the query and never leaves it.
    /// </summary>
    internal IQueryable<Listing> Counterparts(Guid selfId, bool includeDismissed = false)
    {
        var minKey = options.Value.MinKeyLength;
        return db.Listings.AsNoTracking()
            .Where(l => l.Status == ListingStatus.Active
                && !l.IsDeleted
                && l.ChipNumber != null
                && db.Listings.Any(self => self.Id == selfId
                    && self.ChipNumber == l.ChipNumber
                    && self.ChipNumber!.Length >= minKey
                    && self.Type != l.Type
                    && self.AuthorId != l.AuthorId)
                && (includeDismissed || !db.MatchDismissals.Any(d => d.ListingId == selfId && d.CounterpartListingId == l.Id)));
    }

    private static IQueryable<ChipCounterpartRow> Rows(IQueryable<Listing> listings, int take) =>
        Project(listings
            .OrderByDescending(l => l.ChipMatchSince)
            .ThenBy(l => l.Id)
            .Take(take + 1));

    private static IQueryable<ChipCounterpartRow> Project(IQueryable<Listing> listings) =>
        listings
            .Select(l => new ChipCounterpartRow(
                l.Id,
                l.Title,
                l.Type,
                l.Species,
                l.OccurredOn,
                l.AreaText,
                l.PublicLocation.Latitude,
                l.PublicLocation.Longitude,
                l.Photos.OrderBy(photo => photo.Position).Select(photo => (Guid?)photo.Id).FirstOrDefault(),
                l.ChipMatchSince));

    private static ChipCounterpartRows Page(List<ChipCounterpartRow> rows, int take) =>
        rows.Count > take ? new ChipCounterpartRows([.. rows.Take(take)], true) : new ChipCounterpartRows(rows, false);

    private static ListingType Opposite(ListingType type) => type == ListingType.Lost ? ListingType.Found : ListingType.Lost;
}
