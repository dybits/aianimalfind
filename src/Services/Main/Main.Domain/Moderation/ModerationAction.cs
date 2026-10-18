namespace Main.Domain.Moderation;

/// <summary>
/// One entry of the audit trail (US-7): who did what to which listing, when and why. Append-only: there is no way to change it.
/// The actor's email is a snapshot of the token claim and is personal data (never logged).
/// </summary>
public sealed class ModerationAction
{
    // For EF Core.
    private ModerationAction()
    {
        ActorEmail = string.Empty;
        Reason = string.Empty;
    }

    private ModerationAction(Guid id, Guid listingId, Guid actorUserId, string actorEmail, ModerationActionKind action, string reason, DateTimeOffset now)
    {
        Id = id;
        ListingId = listingId;
        ActorUserId = actorUserId;
        ActorEmail = actorEmail;
        Action = action;
        Reason = reason;
        OccurredAt = now;
    }

    public Guid Id { get; private set; }

    public Guid ListingId { get; private set; }

    public Guid ActorUserId { get; private set; }

    public string ActorEmail { get; private set; }

    public ModerationActionKind Action { get; private set; }

    public string Reason { get; private set; }

    public DateTimeOffset OccurredAt { get; private set; }

    /// <summary>Creates an audit entry. The reason must be 1 to 500 characters.</summary>
    /// <exception cref="DomainException">The reason is empty or too long.</exception>
    public static ModerationAction Create(
        Guid id,
        Guid listingId,
        Guid actorUserId,
        string actorEmail,
        ModerationActionKind action,
        string? reason,
        DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(actorEmail);
        if (!Enum.IsDefined(action))
        {
            throw new ArgumentOutOfRangeException(nameof(action));
        }

        return new ModerationAction(id, listingId, actorUserId, actorEmail.Trim(), action, ModerationReason.Normalize(reason), now);
    }
}
