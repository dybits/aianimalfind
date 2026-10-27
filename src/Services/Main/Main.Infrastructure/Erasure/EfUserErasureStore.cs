using System.Linq.Expressions;
using Main.Application.Erasure;
using Main.Domain.Authors;
using Main.Infrastructure.Outbox;
using Main.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Main.Infrastructure.Erasure;

/// <summary>
/// The data steps of an account erasure over EF Core (FEAT-010). Deletes and updates are set-based statements (<c>ExecuteDelete</c> /
/// <c>ExecuteUpdate</c>) that run inside the open transaction of the unit of work; nothing is loaded into the change tracker except the
/// author row and the new folder rows, which the unit of work's save writes. Every method is idempotent.
/// <para>
/// The SQL of these statements is verified by the manual check against the dev database; the shapes of the queries that need care
/// (the outbox payload match) are unit-tested through <c>ToQueryString</c>.
/// </para>
/// </summary>
internal sealed class EfUserErasureStore(MainDbContext db) : IUserErasureStore
{
    /// <summary>How many listing ids one outbox statement matches (one <c>LIKE</c> per id).</summary>
    internal const int OutboxBatchSize = 50;

    public async Task UpsertErasedAuthorAsync(Guid userId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        // Tracked on purpose: the tombstone is written by the unit of work's save, in the same transaction as the deletes.
        var author = await db.Authors.FirstOrDefaultAsync(candidate => candidate.UserId == userId, cancellationToken);
        if (author is null)
        {
            db.Authors.Add(Author.CreateErased(userId, now));
            return;
        }

        author.Erase(now);
    }

    public async Task<IReadOnlyList<Guid>> GetListingIdsAsync(Guid userId, CancellationToken cancellationToken) =>
        await ListingIds(userId).ToListAsync(cancellationToken);

    public Task<int> DeleteReportsOfAuthorListingsAsync(Guid userId, CancellationToken cancellationToken) =>
        ReportsAboutListingsOf(userId).ExecuteDeleteAsync(cancellationToken);

    public async Task<int> DeletePhotoUploadedMessagesAsync(IReadOnlyCollection<Guid> listingIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(listingIds);

        var deleted = 0;
        foreach (var batch in listingIds.Chunk(OutboxBatchSize))
        {
            deleted += await PhotoUploadedMessages(batch).ExecuteDeleteAsync(cancellationToken);
        }

        return deleted;
    }

    public Task<int> DeleteListingsAsync(Guid userId, CancellationToken cancellationToken) =>
        db.Listings.Where(listing => listing.AuthorId == userId).ExecuteDeleteAsync(cancellationToken);

    public Task NullReporterCommentsAsync(Guid userId, CancellationToken cancellationToken) =>
        db.ListingReports
            .Where(report => report.ReporterId == userId && report.Comment != null)
            .ExecuteUpdateAsync(setters => setters.SetProperty(report => report.Comment, (string?)null), cancellationToken);

    public Task NullActorEmailsAsync(Guid userId, CancellationToken cancellationToken) =>
        db.ModerationActions
            .Where(action => action.ActorUserId == userId && action.ActorEmail != null)
            .ExecuteUpdateAsync(setters => setters.SetProperty(action => action.ActorEmail, (string?)null), cancellationToken);

    public async Task AddFolderErasuresAsync(IReadOnlyCollection<Guid> listingIds, DateTimeOffset now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(listingIds);

        if (listingIds.Count == 0)
        {
            return;
        }

        var existing = (await db.PhotoFolderErasures
            .AsNoTracking()
            .Where(erasure => listingIds.Contains(erasure.ListingId))
            .Select(erasure => erasure.ListingId)
            .ToListAsync(cancellationToken)).ToHashSet();

        db.PhotoFolderErasures.AddRange(listingIds.Where(id => !existing.Contains(id)).Select(id => new PhotoFolderErasure(id, now)));
    }

    /// <summary>Holds one match text; reading it through a member of a constant makes EF treat it as a parameter.</summary>
    private sealed record Needle(string Value);

    /// <summary>The ids of every listing of the author, soft-deleted ones included (no query filter exists).</summary>
    internal IQueryable<Guid> ListingIds(Guid userId) =>
        db.Listings.AsNoTracking().Where(listing => listing.AuthorId == userId).Select(listing => listing.Id);

    /// <summary>The reports (by anyone) about the author's listings.</summary>
    internal IQueryable<Main.Domain.Moderation.ListingReport> ReportsAboutListingsOf(Guid userId) =>
        db.ListingReports.Where(report => db.Listings.Any(listing => listing.Id == report.ListingId && listing.AuthorId == userId));

    /// <summary>
    /// The <c>PhotoUploadedV1</c> outbox rows (dispatched or not: they all hold the exact point) whose payload names one of the
    /// listings. The payload is JSON written by <see cref="OutboxWriter"/> with camelCase names, so a listing is found by
    /// <c>"listingId":"&lt;id&gt;"</c>. The needles are canonical GUID text built here, never user input.
    /// </summary>
    internal IQueryable<OutboxMessage> PhotoUploadedMessages(IReadOnlyCollection<Guid> listingIds)
    {
        var message = Expression.Parameter(typeof(OutboxMessage), "message");
        var payload = Expression.Property(message, nameof(OutboxMessage.Payload));
        var contains = typeof(string).GetMethod(nameof(string.Contains), [typeof(string)])!;

        // The needle is read from a holder object, so EF binds it as a SQL parameter (not an inlined literal) and reuses the compiled
        // query and the SQL plan whatever the ids are.
        Expression? matchesAnyListing = null;
        foreach (var id in listingIds)
        {
            var needle = Expression.Property(Expression.Constant(new Needle($"\"listingId\":\"{id:D}\"")), nameof(Needle.Value));
            Expression matches = Expression.Call(payload, contains, needle);
            matchesAnyListing = matchesAnyListing is null ? matches : Expression.OrElse(matchesAnyListing, matches);
        }

        if (matchesAnyListing is null)
        {
            return db.OutboxMessages.Where(_ => false);
        }

        var isPhotoUploaded = Expression.Equal(Expression.Property(message, nameof(OutboxMessage.Type)), Expression.Constant(OutboxWriter.PhotoUploadedType));
        var predicate = Expression.Lambda<Func<OutboxMessage, bool>>(Expression.AndAlso(isPhotoUploaded, matchesAnyListing), message);
        return db.OutboxMessages.Where(predicate);
    }
}
