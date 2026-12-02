using System.Text.Json;
using AIAnimalFind.Contracts.Listings;
using Main.Domain.Listings;
using Main.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Main.Infrastructure.Outbox;

/// <summary>EF Core implementation of <see cref="IListingStateOutboxStore"/>. The SQL is verified by the manual session; the logic around it is unit-tested through the port.</summary>
internal sealed class EfListingStateOutboxStore(MainDbContext db) : IListingStateOutboxStore
{
    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);

    public async Task<IReadOnlyList<PendingListingState>> GetPendingAsync(CancellationToken cancellationToken)
    {
        var rows = await PendingQuery()
            .Select(message => new { message.Id, message.Type, message.Payload, message.OccurredAt })
            .ToListAsync(cancellationToken);

        var result = new List<PendingListingState>(rows.Count);
        foreach (var row in rows)
        {
            if (row.Type == OutboxWriter.ListingErasedType)
            {
                var erased = TryParseErased(row.Payload);
                result.Add(erased is null
                    ? new PendingListingState(row.Id, Guid.Empty, null, row.OccurredAt, PendingKind.Unreadable)
                    : new PendingListingState(row.Id, erased.ListingId, null, row.OccurredAt, PendingKind.Erased));
                continue;
            }

            if (row.Type == OutboxWriter.ListingPurgedType)
            {
                var purged = ListingPurgedV1.TryParse(row.Payload);
                if (purged is not null)
                {
                    result.Add(new PendingListingState(row.Id, purged.ListingId, null, row.OccurredAt, PendingKind.Purged));
                }

                continue;
            }

            var payload = ListingStateChangedV1.TryParse(row.Payload);
            if (payload is not null)
            {
                result.Add(new PendingListingState(row.Id, payload.ListingId, payload.TraceParent, row.OccurredAt));
            }
        }

        return result;
    }

    /// <summary>The pending rows of the three types, oldest first, one page (pinned by a query-shape test).</summary>
    internal IQueryable<OutboxMessage> PendingQuery() =>
        db.OutboxMessages.AsNoTracking()
            .Where(message => message.DispatchedAt == null && (message.Type == OutboxWriter.ListingStateChangedType || message.Type == OutboxWriter.ListingErasedType || message.Type == OutboxWriter.ListingPurgedType))
            .OrderBy(message => message.OccurredAt)
            .Take(IListingStateOutboxStore.PageSize);

    private static ListingErasedV1? TryParseErased(string payload)
    {
        try
        {
            var parsed = JsonSerializer.Deserialize<ListingErasedV1>(payload, _json);
            return parsed is not null && parsed.ListingId != Guid.Empty ? parsed : null;
        }
        catch (JsonException)
        {
            return null;
        }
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
