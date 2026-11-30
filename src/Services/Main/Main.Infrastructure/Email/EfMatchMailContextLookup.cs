using Main.Application.Email;
using Main.Application.MatchEmails;
using Main.Infrastructure.MatchEmails;
using Main.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Main.Infrastructure.Email;

/// <summary>
/// What a match e-mail says, read at send time (FEAT-025): the recipient's own listing (id and generated title) and the counterpart's type, species
/// and approximate area - public columns of exactly two listings, nothing else (no chip, no point, no author, no photo). The facts for the
/// eligibility re-check come from the same queries as the queue pass.
/// </summary>
internal sealed class EfMatchMailContextLookup(MainDbContext db, IMatchEligibilityQueries eligibility) : IMatchMailContextLookup
{
    public async Task<MatchMailLookup?> FindAsync(Guid matchNoticeId, CancellationToken cancellationToken)
    {
        var row = await PairQuery(matchNoticeId).FirstOrDefaultAsync(cancellationToken);
        if (row is null)
        {
            return null;
        }

        var pair = new PairKey(row.ListingId, row.CounterpartListingId);

        var facts = (await eligibility.GetFactsAsync([pair], cancellationToken)).SingleOrDefault();
        if (facts is null || !facts.Known)
        {
            return null;
        }

        var context = await ContextQuery(pair).FirstOrDefaultAsync(cancellationToken);
        return context is null ? null : new MatchMailLookup(context, facts);
    }

    /// <summary>The two listing ids of the notice.</summary>
    internal IQueryable<EfMatchEligibilityQueries.PairRow> PairQuery(Guid matchNoticeId) =>
        db.MatchNotices.AsNoTracking()
            .Where(notice => notice.Id == matchNoticeId)
            .Select(notice => new EfMatchEligibilityQueries.PairRow(notice.ListingId, notice.CounterpartListingId));

    /// <summary>The public columns of the two listings the mail names.</summary>
    internal IQueryable<MatchMailContext> ContextQuery(PairKey pair)
    {
        var ownId = pair.ListingId;
        var otherId = pair.CounterpartListingId;
        return from own in db.Listings.AsNoTracking().Where(listing => listing.Id == ownId)
               from other in db.Listings.AsNoTracking().Where(listing => listing.Id == otherId)
               select new MatchMailContext(own.Id, own.Title, other.Type, other.Species, other.AreaText);
    }
}
