using Main.Application.Listings.ChipMatching;
using Main.Application.MatchEmails;
using Main.Domain.Listings;
using Main.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Main.Infrastructure.MatchEmails;

/// <summary>
/// The reads behind the match e-mails (FEAT-025): the chip seeds and the facts of directed pairs. Each method is a few short queries on indexed keys,
/// projections only (ids, flags, no title, no chip, no coordinates), no tracking. The chip hold uses the same live chip query as the matches page.
/// </summary>
internal sealed class EfMatchEligibilityQueries(MainDbContext db, IChipMatchQueries chipQueries) : IMatchEligibilityQueries
{
    public async Task<IReadOnlyList<Guid>> GetChipSeedsAsync(DateTimeOffset since, int take, CancellationToken cancellationToken) =>
        await SeedsQuery(since, take).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<PairFacts>> GetFactsAsync(IReadOnlyCollection<PairKey> pairs, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(pairs);

        if (pairs.Count == 0)
        {
            return [];
        }

        var listingIds = pairs.SelectMany(pair => new[] { pair.ListingId, pair.CounterpartListingId }).Distinct().ToList();
        var listings = (await ListingsQuery(listingIds).ToListAsync(cancellationToken)).ToDictionary(row => row.Id);

        var authorIds = pairs.Where(pair => listings.ContainsKey(pair.ListingId)).Select(pair => listings[pair.ListingId].AuthorId).Distinct().ToList();
        var authors = (await AuthorsQuery(authorIds).ToListAsync(cancellationToken)).ToDictionary(row => row.UserId);

        var ownIds = pairs.Select(pair => pair.ListingId).Distinct().ToList();
        var counterpartIds = pairs.Select(pair => pair.CounterpartListingId).Distinct().ToList();
        var dismissed = (await DismissalsQuery(ownIds, counterpartIds).ToListAsync(cancellationToken)).Select(row => new PairKey(row.ListingId, row.CounterpartListingId)).ToHashSet();

        // The chip hold is asked only for the own listings that carry a chip at all.
        var holds = new Dictionary<Guid, bool>();
        foreach (var id in ownIds.Where(id => listings.TryGetValue(id, out var row) && row.ChipMatchSince is not null))
        {
            holds[id] = await chipQueries.HasLiveChipMatchAsync(id, cancellationToken);
        }

        return [.. pairs.Select(pair => Facts(pair, listings, authors, dismissed, holds))];
    }

    internal IQueryable<Guid> SeedsQuery(DateTimeOffset since, int take) =>
        db.Listings.AsNoTracking()
            .Where(listing => listing.ChipMatchSince != null && listing.ChipMatchSince >= since && listing.Status == ListingStatus.Active && !listing.IsDeleted)
            .OrderBy(listing => listing.ChipMatchSince)
            .ThenBy(listing => listing.Id)
            .Select(listing => listing.Id)
            .Take(take);

    internal IQueryable<ListingRow> ListingsQuery(IReadOnlyCollection<Guid> ids)
    {
        var wanted = ids.ToList();
        return db.Listings.AsNoTracking()
            .Where(listing => wanted.Contains(listing.Id))
            .Select(listing => new ListingRow(listing.Id, listing.AuthorId, listing.Type, listing.Status, listing.IsDeleted, listing.ChipMatchSince));
    }

    internal IQueryable<AuthorRow> AuthorsQuery(IReadOnlyCollection<Guid> userIds)
    {
        var wanted = userIds.ToList();
        return db.Authors.AsNoTracking()
            .Where(author => wanted.Contains(author.UserId))
            .Select(author => new AuthorRow(author.UserId, author.ErasedAt != null, author.EmailVerified, author.AiMatchEmails));
    }

    internal IQueryable<PairRow> DismissalsQuery(IReadOnlyCollection<Guid> ownIds, IReadOnlyCollection<Guid> counterpartIds)
    {
        var own = ownIds.ToList();
        var other = counterpartIds.ToList();
        return db.MatchDismissals.AsNoTracking()
            .Where(dismissal => own.Contains(dismissal.ListingId) && other.Contains(dismissal.CounterpartListingId))
            .Select(dismissal => new PairRow(dismissal.ListingId, dismissal.CounterpartListingId));
    }

    private static PairFacts Facts(
        PairKey pair,
        Dictionary<Guid, ListingRow> listings,
        Dictionary<Guid, AuthorRow> authors,
        HashSet<PairKey> dismissed,
        Dictionary<Guid, bool> holds)
    {
        if (!listings.TryGetValue(pair.ListingId, out var own) || !listings.TryGetValue(pair.CounterpartListingId, out var other))
        {
            return new PairFacts(pair, false, Guid.Empty, false, false, false, false, false, false, false, false, false, false);
        }

        var known = authors.TryGetValue(own.AuthorId, out var author);
        return new PairFacts(
            pair,
            true,
            own.AuthorId,
            own.Status == ListingStatus.Active && !own.IsDeleted,
            other.Status == ListingStatus.Active && !other.IsDeleted,
            own.Type != other.Type,
            own.AuthorId == other.AuthorId,
            known,
            known && author!.Erased,
            known && author!.Verified,
            known && author!.AiMatchEmails,
            dismissed.Contains(pair),
            holds.GetValueOrDefault(pair.ListingId));
    }

    /// <summary>Two listing ids as a plain row (a struct is not projected by the query).</summary>
    internal sealed record PairRow(Guid ListingId, Guid CounterpartListingId);

    /// <summary>The columns of a listing the rules need.</summary>
    internal sealed record ListingRow(Guid Id, Guid AuthorId, ListingType Type, ListingStatus Status, bool IsDeleted, DateTimeOffset? ChipMatchSince);

    /// <summary>The columns of an author the rules need.</summary>
    internal sealed record AuthorRow(Guid UserId, bool Erased, bool Verified, bool AiMatchEmails);
}
