using System.Diagnostics;
using System.Text.Json;
using AIAnimalFind.Contracts.Listings;
using Main.Application.Abstractions;
using Main.Infrastructure.Persistence;

namespace Main.Infrastructure.Outbox;

/// <summary>
/// Adds the integration events of a change to the current context, so they are saved by the same <c>SaveChanges</c> and the same
/// transaction as the change itself (BR-12). It writes rows only; <see cref="ListingStateDispatcher"/> delivers them after the commit.
/// </summary>
internal sealed class OutboxWriter(MainDbContext db) : IOutbox
{
    internal const string ListingStateChangedType = "ListingStateChangedV1";
    internal const string ListingErasedType = nameof(ListingErasedV1);

    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);

    public void AddListingStateChanged(Guid listingId, DateTimeOffset occurredAt)
    {
        if (listingId == Guid.Empty)
        {
            throw new ArgumentException("The listing id must not be empty.", nameof(listingId));
        }

        var payload = new ListingStateChangedV1(listingId, Activity.Current?.Id);

        // The message id is a version 7 GUID on purpose: consumers de-duplicate by it. It is not a key (ADR-0003); the row key is sequential.
        db.OutboxMessages.Add(new OutboxMessage(Guid.CreateVersion7(occurredAt), ListingStateChangedType, JsonSerializer.Serialize(payload, _json), occurredAt));
    }

    public void AddListingErased(Guid listingId, DateTimeOffset occurredAt)
    {
        // Carries the listing id only (FEAT-010): no author, location or text.
        var message = new ListingErasedV1(Guid.CreateVersion7(occurredAt), occurredAt, listingId);

        db.OutboxMessages.Add(new OutboxMessage(message.MessageId, ListingErasedType, JsonSerializer.Serialize(message, _json), occurredAt));
    }
}

/// <summary>The payload of an outbox row of type <c>ListingStateChangedV1</c>: only the id (the dispatcher reads the current row) and the trace parent.</summary>
/// <param name="ListingId">The listing whose state document must be rewritten.</param>
/// <param name="TraceParent">The W3C trace parent of the request that caused the change, when there was one.</param>
internal sealed record ListingStateChangedV1(Guid ListingId, string? TraceParent)
{
    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);

    /// <summary>Reads a payload; <see langword="null"/> when it is not a valid <c>ListingStateChangedV1</c>.</summary>
    public static ListingStateChangedV1? TryParse(string payload)
    {
        try
        {
            var parsed = JsonSerializer.Deserialize<ListingStateChangedV1>(payload, _json);
            return parsed is not null && parsed.ListingId != Guid.Empty ? parsed : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
