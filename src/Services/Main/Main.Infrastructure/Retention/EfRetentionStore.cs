using Main.Application.Email;
using Main.Application.Listings.Retention;
using Main.Domain.Email;
using Main.Domain.Listings;
using Main.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Main.Infrastructure.Retention;

/// <summary>
/// The reads of the retention pass over EF Core (FEAT-028, ADR-0039). Every list query starts from the filtered index <c>IX_Listings_RetentionDue</c> (Closed, not deleted, with a date) and is
/// capped; "mailable" is Main's snapshot of the author (<c>EmailVerified</c>, not erased). The real SQL is checked by the manual check M-28.2 (unit tests pin the query shapes only, ADR-0006).
/// </summary>
internal sealed class EfRetentionStore(MainDbContext db) : IRetentionStore
{
    public async Task<IReadOnlyList<Listing>> GetClosedWithoutDateAsync(int max, CancellationToken cancellationToken) =>
        await ClosedWithoutDate(max).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<AuthorToWarn>> GetAuthorsToWarnAsync(DateTimeOffset now, int max, CancellationToken cancellationToken) =>
        await WarningAuthors(now + ListingRetention.WarningLead, max).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<Guid>> GetDueListingIdsAsync(DateTimeOffset now, int max, CancellationToken cancellationToken) =>
        await Due(now, max).ToListAsync(cancellationToken);

    public Task<bool> IsAuthorMailableAsync(Guid authorId, CancellationToken cancellationToken) =>
        MailableAuthor(authorId).AnyAsync(cancellationToken);

    public async Task<RetentionBacklog> GetDueBacklogAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        var row = await Backlog(now).FirstOrDefaultAsync(cancellationToken);
        return row is null ? new RetentionBacklog(0, null) : new RetentionBacklog(row.Count, row.Oldest);
    }

    /// <summary>Closed, not deleted listings that never got a deletion date (tracked: the pass sets it).</summary>
    internal IQueryable<Listing> ClosedWithoutDate(int max) =>
        db.Listings
            .Where(listing => listing.Status == ListingStatus.Closed && !listing.IsDeleted && listing.RetentionDueAt == null)
            .OrderBy(listing => listing.ClosedAt)
            .Take(max);

    /// <summary>The authors whose address can be mailed: verified (Main's snapshot) and not erased.</summary>
    internal IQueryable<Main.Domain.Authors.Author> Mailable() =>
        db.Authors.AsNoTracking().Where(author => author.EmailVerified && author.ErasedAt == null);

    /// <summary>
    /// The listings in the warning window of a mailable author who has no warning waiting in the outbox: Closed, not deleted, not warned, date at most <paramref name="horizon"/>.
    /// A warning that failed for good does not count as waiting (the unique index ignores it too), but its listings are stamped, so they are not in the window any more.
    /// </summary>
    internal IQueryable<Listing> InWarningWindow(DateTimeOffset horizon) =>
        db.Listings.AsNoTracking()
            .Where(listing => listing.Status == ListingStatus.Closed
                && !listing.IsDeleted
                && listing.RetentionDueAt != null
                && listing.RetentionDueAt <= horizon
                && listing.RetentionNoticeAt == null
                && db.Authors.Any(author => author.UserId == listing.AuthorId && author.EmailVerified && author.ErasedAt == null)
                && !db.EmailOutbox.Any(mail => mail.Kind == EmailKind.ListingRetentionWarning && mail.RecipientUserId == listing.AuthorId && mail.FailedAt == null));

    /// <summary>
    /// The authors to warn with how many listings each has in the window. The order is on the grouping key <b>before</b> the projection: SQL Server cannot order by a member of a projected
    /// constructor (the first version of this query did and never ran, D-4).
    /// </summary>
    internal IQueryable<AuthorToWarn> WarningAuthors(DateTimeOffset horizon, int max) =>
        InWarningWindow(horizon)
            .GroupBy(listing => listing.AuthorId)
            .OrderBy(group => group.Key)
            .Take(max)
            .Select(group => new AuthorToWarn(group.Key, group.Count()));

    /// <summary>The one author when the address can be mailed (verified snapshot, not erased); no row otherwise.</summary>
    internal IQueryable<Main.Domain.Authors.Author> MailableAuthor(Guid authorId) =>
        Mailable().Where(author => author.UserId == authorId);

    /// <summary>The listings the rule may delete now: date reached and either warned or the author cannot be mailed. The deleting transaction checks the rule again.</summary>
    internal IQueryable<Guid> Due(DateTimeOffset now, int max) =>
        db.Listings.AsNoTracking()
            .Where(listing => listing.Status == ListingStatus.Closed
                && !listing.IsDeleted
                && listing.RetentionDueAt != null
                && listing.RetentionDueAt <= now
                && (listing.RetentionNoticeAt != null
                    || !db.Authors.Any(author => author.UserId == listing.AuthorId && author.EmailVerified && author.ErasedAt == null)))
            .OrderBy(listing => listing.RetentionDueAt)
            .Take(max)
            .Select(listing => listing.Id);

    /// <summary>The count and the oldest date of the listings that are past their date and not deleted (warned or not).</summary>
    internal IQueryable<BacklogRow> Backlog(DateTimeOffset now) =>
        db.Listings.AsNoTracking()
            .Where(listing => listing.Status == ListingStatus.Closed && !listing.IsDeleted && listing.RetentionDueAt != null && listing.RetentionDueAt <= now)
            .GroupBy(_ => 1)
            .Select(group => new BacklogRow(group.Count(), group.Min(listing => listing.RetentionDueAt)));

    /// <summary>The raw backlog row.</summary>
    internal sealed record BacklogRow(int Count, DateTimeOffset? Oldest);
}
