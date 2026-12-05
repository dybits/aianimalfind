using System.Linq.Expressions;
using Main.Infrastructure.Outbox;
using Main.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Main.Infrastructure.Erasure;

/// <summary>
/// The statements that account erasure (<see cref="EfUserErasureStore"/>, FEAT-010) and the listing purge (<see cref="EfListingPurgeStore"/>, FEAT-028) share, so both delete the
/// data of a listing through one tested implementation. Behaviour is exactly the one erasure always had; the shapes are pinned by <c>ToQueryString</c> tests.
/// </summary>
internal static class ErasureQueries
{
    /// <summary>How many listing ids one statement matches (one <c>LIKE</c> per id in the outbox match).</summary>
    internal const int OutboxBatchSize = 50;

    /// <summary>Holds one match text; reading it through a member of a constant makes EF treat it as a parameter.</summary>
    private sealed record Needle(string Value);

    /// <summary>
    /// The outbox rows of type <paramref name="type"/> (dispatched or not) whose payload names one of the listings. The payload is JSON written by <see cref="OutboxWriter"/> with
    /// camelCase names, so a listing is found by <c>"listingId":"&lt;id&gt;"</c>. The needles are canonical GUID text built here, never user input.
    /// </summary>
    internal static IQueryable<OutboxMessage> OutboxMessagesNaming(MainDbContext db, string type, IReadOnlyCollection<Guid> listingIds)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(listingIds);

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

        var isType = Expression.Equal(Expression.Property(message, nameof(OutboxMessage.Type)), Expression.Constant(type));
        var predicate = Expression.Lambda<Func<OutboxMessage, bool>>(Expression.AndAlso(isType, matchesAnyListing), message);
        return db.OutboxMessages.Where(predicate);
    }

    /// <summary>The match confirmations made by or about the listings, in both directions (FEAT-029). The statement of <see cref="DeleteMatchDataAsync"/>; internal so a test can translate it.</summary>
    internal static IQueryable<Main.Domain.Matching.MatchConfirmation> ConfirmationsOf(MainDbContext db, Guid[] listingIds) =>
        db.MatchConfirmations.Where(row => listingIds.Contains(row.ListingId) || listingIds.Contains(row.CounterpartListingId));

    /// <summary>
    /// Deletes the match data of the listings (FEAT-017, FEAT-025): the dismissals and match confirmations made on them or about them, the seen markers, the match-mail ledger rows on either side (after the
    /// match mails that still wait for them: the outbox row has a key to the notice) and the AI signal rows. Returns the number of rows (the queued mails excluded).
    /// </summary>
    internal static async Task<int> DeleteMatchDataAsync(MainDbContext db, IReadOnlyCollection<Guid> listingIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(listingIds);

        var deleted = 0;
        foreach (var batch in listingIds.Chunk(OutboxBatchSize))
        {
            // Dismissals in both directions: the ones the owner made and the ones other people made about the listings.
            deleted += await db.MatchDismissals.Where(row => batch.Contains(row.ListingId) || batch.Contains(row.CounterpartListingId)).ExecuteDeleteAsync(cancellationToken);
            // Confirmations (FEAT-029) the same way: the ones the owner made and the ones about the listings (no foreign key on the counterpart column).
            deleted += await ConfirmationsOf(db, batch).ExecuteDeleteAsync(cancellationToken);
            deleted += await db.MatchSeen.Where(row => batch.Contains(row.ListingId)).ExecuteDeleteAsync(cancellationToken);

            await db.EmailOutbox
                .Where(item => item.MatchNoticeId != null && db.MatchNotices.Any(notice => notice.Id == item.MatchNoticeId && (batch.Contains(notice.ListingId) || batch.Contains(notice.CounterpartListingId))))
                .ExecuteDeleteAsync(cancellationToken);
            deleted += await db.MatchNotices.Where(row => batch.Contains(row.ListingId) || batch.Contains(row.CounterpartListingId)).ExecuteDeleteAsync(cancellationToken);
            deleted += await db.ListingAiSignals.Where(row => batch.Contains(row.ListingId)).ExecuteDeleteAsync(cancellationToken);
        }

        return deleted;
    }
}
