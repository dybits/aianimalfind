using Main.Domain.Listings;
using Main.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Main.Infrastructure.Outbox;

/// <summary>EF Core implementation of <see cref="IListingStateOutboxStore"/>. The SQL is verified by the manual session; the logic around it is unit-tested through the port.</summary>
internal sealed class EfListingStateOutboxStore(MainDbContext db) : IListingStateOutboxStore
{
    public async Task<IReadOnlyList<PendingListingState>> GetPendingAsync(CancellationToken cancellationToken)
    {
        var rows = await db.OutboxMessages.AsNoTracking()
            .Where(message => message.DispatchedAt == null && message.Type == OutboxWriter.ListingStateChangedType)
            .OrderBy(message => message.OccurredAt)
            .Take(IListingStateOutboxStore.PageSize)
            .Select(message => new { message.Id, message.Payload, message.OccurredAt })
            .ToListAsync(cancellationToken);

        var result = new List<PendingListingState>(rows.Count);
        foreach (var row in rows)
        {
            var payload = ListingStateChangedV1.TryParse(row.Payload);
            if (payload is not null)
            {
                result.Add(new PendingListingState(row.Id, payload.ListingId, payload.TraceParent, row.OccurredAt));
            }
        }

        return result;
    }

    public async Task<long?> GetSignalVersionAsync(Guid listingId, CancellationToken cancellationToken)
    {
        var version = await db.ListingAiSignals.AsNoTracking()
            .Where(signal => signal.ListingId == listingId)
            .Select(signal => signal.Version)
            .FirstOrDefaultAsync(cancellationToken);
        return version is null ? null : ListingStateDocumentBuilder.VersionOf(version);
    }

    public Task<Listing?> GetListingAsync(Guid listingId, CancellationToken cancellationToken) =>
        db.Listings.AsNoTracking().Include(listing => listing.Photos).FirstOrDefaultAsync(listing => listing.Id == listingId, cancellationToken);

    public async Task MarkDispatchedAsync(IReadOnlyCollection<Guid> outboxIds, DateTimeOffset now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(outboxIds);

        var rows = await db.OutboxMessages.Where(message => outboxIds.Contains(message.Id)).ToListAsync(cancellationToken);
        foreach (var row in rows)
        {
            row.MarkDispatched(now);
        }

        await db.SaveChangesAsync(cancellationToken);
    }

}
