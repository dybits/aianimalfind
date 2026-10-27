using Main.Domain.Listings;

namespace Main.Domain.Moderation;

/// <summary>
/// One entry of the audit trail (US-7): who did what to which listing, when and why. Append-only: there is no way to change it.
/// The actor's email is a snapshot of the token claim and is personal data (never logged); it is removed when the actor deletes the account (FEAT-010).
/// </summary>
public sealed class ModerationAction
{
    // For EF Core.
    private ModerationAction()
    {
        Reason = string.Empty;
    }

    private ModerationAction(Guid id, Guid listingId, Guid actorUserId, string? actorEmail, ModerationActionKind action, string reason, DateTimeOffset now, ListingStatus? resultingStatus, bool activeLimitApplied)
    {
        Id = id;
        ListingId = listingId;
        ActorUserId = actorUserId;
        ActorEmail = actorEmail;
        Action = action;
        Reason = reason;
        OccurredAt = now;
        ResultingStatus = resultingStatus;
        ActiveLimitApplied = activeLimitApplied;
    }

    public Guid Id { get; private set; }

    public Guid ListingId { get; private set; }

    public Guid ActorUserId { get; private set; }

    /// <summary>The actor's email at that time; <see langword="null"/> after the actor deleted the account.</summary>
    public string? ActorEmail { get; private set; }

    public ModerationActionKind Action { get; private set; }

    public string Reason { get; private set; }

    public DateTimeOffset OccurredAt { get; private set; }

    /// <summary>The status the listing had after the action (Removed, Active or Closed); <see langword="null"/> for a dismissal and for entries written before this was recorded.</summary>
    public ListingStatus? ResultingStatus { get; private set; }

    /// <summary>True when a restore ended Closed instead of Active because the author already had the maximum of Active listings.</summary>
    public bool ActiveLimitApplied { get; private set; }

    /// <summary>Creates an audit entry. The reason must be 1 to 500 characters.</summary>
    /// <exception cref="DomainException">The reason is empty or too long.</exception>
    public static ModerationAction Create(
        Guid id,
        Guid listingId,
        Guid actorUserId,
        string actorEmail,
        ModerationActionKind action,
        string? reason,
        DateTimeOffset now,
        ListingStatus? resultingStatus = null,
        bool activeLimitApplied = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(actorEmail);
        if (!Enum.IsDefined(action))
        {
            throw new ArgumentOutOfRangeException(nameof(action));
        }

        if (resultingStatus is { } status && !Enum.IsDefined(status))
        {
            throw new ArgumentOutOfRangeException(nameof(resultingStatus));
        }

        return new ModerationAction(id, listingId, actorUserId, actorEmail.Trim(), action, ModerationReason.Normalize(reason), now, resultingStatus, activeLimitApplied);
    }
}
