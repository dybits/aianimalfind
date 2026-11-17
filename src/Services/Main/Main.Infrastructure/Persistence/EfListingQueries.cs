using Main.Application.Abstractions;
using Main.Application.Listings.ChipMatching;
using Main.Domain.Listings;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Main.Infrastructure.Persistence;

/// <summary>
/// The read side of listings: <c>AsNoTracking</c> projections to plain records. The query builders are internal so that unit tests
/// can translate them to SQL text (never executed) and pin their shape: the public projection selects no exact location, no chip
/// number and no phone number.
/// </summary>
internal sealed class EfListingQueries(MainDbContext db, IOptions<ChipMatchingOptions>? chipOptions = null) : IListingQueries
{
    public Task<PublicListingRow?> GetPublicAsync(Guid id, CancellationToken cancellationToken) =>
        PublicRow(id).FirstOrDefaultAsync(cancellationToken);

    public Task<AuthorOnlyRow?> GetAuthorOnlyAsync(Guid id, Guid authorId, CancellationToken cancellationToken) =>
        AuthorOnlyRowOf(id, authorId).FirstOrDefaultAsync(cancellationToken);

    public Task<ContactRow?> GetContactAsync(Guid id, CancellationToken cancellationToken) =>
        ContactRowOf(id).FirstOrDefaultAsync(cancellationToken);

    public Task<string?> GetAuthorEmailAsync(Guid authorId, CancellationToken cancellationToken) =>
        AuthorEmail(authorId).FirstOrDefaultAsync(cancellationToken);

    public Task<PhotoAccessRow?> GetPhotoAccessAsync(Guid listingId, Guid photoId, CancellationToken cancellationToken) =>
        PhotoAccess(listingId, photoId).FirstOrDefaultAsync(cancellationToken);

    public async Task<MyListingsPage> GetMyListingsAsync(Guid authorId, int page, int pageSize, CancellationToken cancellationToken)
    {
        var total = await MyListings(authorId).CountAsync(cancellationToken);
        if (total == 0)
        {
            return new MyListingsPage([], 0);
        }

        var items = await MyListingsRows(authorId, page, pageSize).ToListAsync(cancellationToken);

        // The badge: one grouped query over the page's Active listings (the query itself leaves out the ones without a chip key).
        var activeIds = items.Where(item => item.Status == ListingStatus.Active).Select(item => item.Id).ToList();
        if (activeIds.Count > 0)
        {
            var counts = await NewMatchCounts(activeIds).ToListAsync(cancellationToken);
            if (counts.Count > 0)
            {
                var byListing = counts.ToDictionary(row => row.ListingId, row => row.Count);
                items = [.. items.Select(item => byListing.TryGetValue(item.Id, out var count) ? item with { NewMatchCount = count } : item)];
            }
        }

        return new MyListingsPage(items, total);
    }

    /// <summary>The public columns of one listing. The exact point, the chip number and the phone number are never selected.</summary>
    internal IQueryable<PublicListingRow> PublicRow(Guid id) =>
        db.Listings
            .AsNoTracking()
            .Where(listing => listing.Id == id)
            .Select(listing => new PublicListingRow(
                listing.Id,
                listing.AuthorId,
                listing.Type,
                listing.Species,
                listing.Status,
                listing.IsDeleted,
                listing.Title,
                listing.AreaText,
                listing.PublicLocation.Latitude,
                listing.PublicLocation.Longitude,
                listing.RadiusMetres,
                listing.OccurredOn,
                listing.Description,
                listing.Breed,
                listing.Colour,
                listing.Size,
                listing.Collar,
                listing.ChipNumber != null,
                listing.SightingOnly,
                listing.ShowEmail,
                listing.ContactPhone != null,
                listing.CreatedAt,
                listing.UpdatedAt,
                listing.Photos.OrderBy(photo => photo.Position).Select(photo => new PhotoRef(photo.Id, photo.Position)).ToList()));

    /// <summary>The author-only columns of one listing of the given author.</summary>
    internal IQueryable<AuthorOnlyRow> AuthorOnlyRowOf(Guid id, Guid authorId) =>
        db.Listings
            .AsNoTracking()
            .Where(listing => listing.Id == id && listing.AuthorId == authorId)
            .Select(listing => new AuthorOnlyRow(
                listing.Location.Latitude,
                listing.Location.Longitude,
                listing.ChipNumber,
                listing.CloseReason,
                listing.ClosedAt,
                listing.RemovalReason,
                listing.RemovedAt,
                listing.Version,
                listing.ContactPhone,
                listing.RadiusMetres));

    /// <summary>
    /// The contact consent and the values behind it, with the author's account email (a join on the author snapshot). Only the contact
    /// use case reads it.
    /// </summary>
    internal IQueryable<ContactRow> ContactRowOf(Guid id) =>
        db.Listings
            .AsNoTracking()
            .Where(listing => listing.Id == id)
            .Select(listing => new ContactRow(
                listing.AuthorId,
                listing.Status,
                listing.IsDeleted,
                listing.ShowEmail,
                listing.ContactPhone,
                db.Authors.Where(author => author.UserId == listing.AuthorId).Select(author => author.Email).FirstOrDefault()));

    /// <summary>The account email snapshot of an author (staff view only).</summary>
    internal IQueryable<string> AuthorEmail(Guid authorId) =>
        db.Authors.AsNoTracking().Where(author => author.UserId == authorId).Select(author => author.Email);

    /// <summary>The visibility facts of a listing, when it has the photo.</summary>
    internal IQueryable<PhotoAccessRow> PhotoAccess(Guid listingId, Guid photoId) =>
        db.Listings
            .AsNoTracking()
            .Where(listing => listing.Id == listingId && listing.Photos.Any(photo => photo.Id == photoId))
            .Select(listing => new PhotoAccessRow(listing.AuthorId, listing.Status, listing.IsDeleted));

    /// <summary>The author's listings that are not deleted (every status).</summary>
    internal IQueryable<Main.Domain.Listings.Listing> MyListings(Guid authorId) =>
        db.Listings.AsNoTracking().Where(listing => listing.AuthorId == authorId && !listing.IsDeleted);

    /// <summary>One page of the author's listings, newest first with the id as tie-break, with the first photo as thumbnail.</summary>
    internal IQueryable<MyListingRow> MyListingsRows(Guid authorId, int page, int pageSize) =>
        MyListings(authorId)
            .OrderByDescending(listing => listing.CreatedAt)
            .ThenByDescending(listing => listing.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(listing => new MyListingRow(
                listing.Id,
                listing.Title,
                listing.Type,
                listing.Species,
                listing.Status,
                listing.AreaText,
                listing.OccurredOn,
                listing.CloseReason,
                listing.Photos.OrderBy(photo => photo.Position).Select(photo => (Guid?)photo.Id).FirstOrDefault(),
                listing.CreatedAt,
                listing.RemovalReason));

    /// <summary>
    /// The number of live, not dismissed chip counterparts of each given Active listing that are newer than the listing's "seen" mark: the later of the
    /// two <c>ChipMatchSince</c> values counts (a counterpart that appeared, or the listing's own chip change). Only listings whose chip has a key are
    /// counted; only chip matches are counted (decision of Gate 2, question 4). The chip number is only compared inside the query.
    /// </summary>
    internal IQueryable<NewMatchCountRow> NewMatchCounts(IReadOnlyCollection<Guid> activeListingIds)
    {
        var minKey = (chipOptions?.Value ?? new ChipMatchingOptions()).MinKeyLength;
        var never = DateTimeOffset.MinValue;
        var ids = activeListingIds.ToList();

        return db.Listings.AsNoTracking()
            .Where(self => ids.Contains(self.Id)
                && self.Status == ListingStatus.Active
                && !self.IsDeleted
                && self.ChipNumber != null
                && self.ChipNumber.Length >= minKey)
            .SelectMany(
                self => db.Listings.Where(l => l.ChipNumber != null
                    && l.ChipNumber == self.ChipNumber
                    && l.Type != self.Type
                    && l.Status == ListingStatus.Active
                    && !l.IsDeleted
                    && l.AuthorId != self.AuthorId
                    && !db.MatchDismissals.Any(d => d.ListingId == self.Id && d.CounterpartListingId == l.Id)),
                (self, counterpart) => new
                {
                    self.Id,
                    Since = (counterpart.ChipMatchSince ?? never) > (self.ChipMatchSince ?? never) ? (counterpart.ChipMatchSince ?? never) : (self.ChipMatchSince ?? never),
                    Seen = db.MatchSeen.Where(seen => seen.ListingId == self.Id).Select(seen => (DateTimeOffset?)seen.SeenAt).FirstOrDefault(),
                })
            .Where(pair => pair.Since > (pair.Seen ?? never))
            .GroupBy(pair => pair.Id)
            .Select(group => new NewMatchCountRow(group.Key, group.Count()));
    }
}

/// <summary>The badge number of one listing.</summary>
internal sealed record NewMatchCountRow(Guid ListingId, int Count);
