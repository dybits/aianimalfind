namespace Main.Infrastructure.Outbox;

/// <summary>
/// One integration event waiting for delivery (<c>main.OutboxMessages</c>). Written in the same transaction as the change that
/// caused it (BR-12). Nothing dispatches the rows in this feature; the later dispatcher marks them with <see cref="DispatchedAt"/>.
/// </summary>
public sealed class OutboxMessage
{
    // For EF Core.
    private OutboxMessage()
    {
        Type = string.Empty;
        Payload = string.Empty;
    }

    public OutboxMessage(Guid messageId, string type, string payload, DateTimeOffset occurredAt)
    {
        MessageId = messageId;
        Type = type;
        Payload = payload;
        OccurredAt = occurredAt;
    }

    /// <summary>The table key (sequential GUID).</summary>
    public Guid Id { get; private set; }

    /// <summary>The id consumers use to de-duplicate (a version 7 GUID; not a key, ADR-0003).</summary>
    public Guid MessageId { get; private set; }

    /// <summary>The contract name, for example <c>PhotoUploadedV1</c>.</summary>
    public string Type { get; private set; }

    /// <summary>The JSON payload of the contract.</summary>
    public string Payload { get; private set; }

    public DateTimeOffset OccurredAt { get; private set; }

    /// <summary>Set by the dispatcher once the event was delivered; <see langword="null"/> while pending.</summary>
    public DateTimeOffset? DispatchedAt { get; private set; }

    public int Attempts { get; private set; }
}
