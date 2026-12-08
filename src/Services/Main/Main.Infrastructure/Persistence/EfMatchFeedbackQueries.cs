using Main.Application.Moderation.MatchFeedback;
using Microsoft.EntityFrameworkCore;

namespace Main.Infrastructure.Persistence;

/// <summary>
/// The read side of the weekly match feedback view (FEAT-034): the moments of the confirmations and of the dismissals that still stand,
/// <c>AsNoTracking</c>, projected to the timestamp only. A row whose own or counterpart listing is soft-deleted is left out, so a deleted
/// listing drops out at once, before its background purge. The query builders are internal so that unit tests can translate them to SQL text
/// (never executed). No index: a scan of two small tables (decision in the architecture, with a revisit trigger).
/// </summary>
internal sealed class EfMatchFeedbackQueries(MainDbContext db) : IMatchFeedbackQueries
{
    public async Task<IReadOnlyList<DateTimeOffset>> GetConfirmedAtAsync(DateTimeOffset fromInclusive, DateTimeOffset toExclusive, CancellationToken cancellationToken) =>
        await ConfirmationsQuery(fromInclusive, toExclusive).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<DateTimeOffset>> GetDismissedAtAsync(DateTimeOffset fromInclusive, DateTimeOffset toExclusive, CancellationToken cancellationToken) =>
        await DismissalsQuery(fromInclusive, toExclusive).ToListAsync(cancellationToken);

    internal IQueryable<DateTimeOffset> ConfirmationsQuery(DateTimeOffset fromInclusive, DateTimeOffset toExclusive) =>
        db.MatchConfirmations.AsNoTracking()
            .Where(c => c.ConfirmedAt >= fromInclusive && c.ConfirmedAt < toExclusive
                && !db.Listings.Any(l => (l.Id == c.ListingId || l.Id == c.CounterpartListingId) && l.IsDeleted))
            .Select(c => c.ConfirmedAt);

    internal IQueryable<DateTimeOffset> DismissalsQuery(DateTimeOffset fromInclusive, DateTimeOffset toExclusive) =>
        db.MatchDismissals.AsNoTracking()
            .Where(d => d.DismissedAt >= fromInclusive && d.DismissedAt < toExclusive
                && !db.Listings.Any(l => (l.Id == d.ListingId || l.Id == d.CounterpartListingId) && l.IsDeleted))
            .Select(d => d.DismissedAt);
}
