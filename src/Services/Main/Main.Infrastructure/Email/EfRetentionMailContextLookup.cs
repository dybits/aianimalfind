using Main.Application.Email;
using Main.Domain.Listings;
using Main.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Main.Infrastructure.Email;

/// <summary>
/// What a retention warning e-mail says, read at send time (FEAT-028): the author's Closed, not deleted, not yet warned listings whose date is at most seven days away - title, id and the day they go -
/// and whether the author's address is still verified. Public listing columns of the author's own listings only; no coordinates, chip number or phone number is read. At most 200 ids are covered by
/// one mail (the first 20 are named); a longer tail is warned by the next mail.
/// </summary>
internal sealed class EfRetentionMailContextLookup(MainDbContext db) : IRetentionMailContextLookup
{
    /// <summary>The most listings one mail covers.</summary>
    internal const int MaxCovered = 200;

    public async Task<RetentionMailContext?> FindAsync(Guid authorId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var rows = await WindowOf(authorId, now + ListingRetention.WarningLead).Take(MaxCovered).ToListAsync(cancellationToken);
        if (rows.Count == 0)
        {
            return null;
        }

        var floor = now + ListingRetention.WarningLead;
        var named = rows
            .Take(RetentionMailContext.MaxNamed)
            .Select(row => new RetentionMailListing(row.Id, row.Title, DateOnly.FromDateTime((row.DueAt > floor ? row.DueAt : floor).UtcDateTime)))
            .ToList();
        var verified = await db.Authors.AsNoTracking().AnyAsync(author => author.UserId == authorId && author.EmailVerified && author.ErasedAt == null, cancellationToken);

        return new RetentionMailContext(named, rows.Count - named.Count, [.. rows.Select(row => row.Id)], verified);
    }

    /// <summary>The author's listings in the window, soonest date first (served by <c>IX_Listings_RetentionDue</c>).</summary>
    internal IQueryable<WindowRow> WindowOf(Guid authorId, DateTimeOffset horizon) =>
        db.Listings.AsNoTracking()
            .Where(listing => listing.AuthorId == authorId
                && listing.Status == ListingStatus.Closed
                && !listing.IsDeleted
                && listing.RetentionDueAt != null
                && listing.RetentionDueAt <= horizon
                && listing.RetentionNoticeAt == null)
            .OrderBy(listing => listing.RetentionDueAt)
            .ThenBy(listing => listing.Id)
            .Select(listing => new WindowRow(listing.Id, listing.Title, listing.RetentionDueAt!.Value));

    /// <summary>One listing of the window.</summary>
    internal sealed record WindowRow(Guid Id, string Title, DateTimeOffset DueAt);
}
