namespace Main.Domain.MatchNotices;

/// <summary>How a match was found (FEAT-025). Stored as a tinyint; the numbers never change.</summary>
public enum MatchNoticeSource : byte
{
    /// <summary>Another author's listing carries the same microchip number (ADR-0027).</summary>
    Chip = 1,

    /// <summary>The AI result document lists the counterpart with a strong score.</summary>
    Ai = 2,
}

/// <summary>Where a notice is in its life. Stored as a tinyint.</summary>
public enum MatchNoticeState : byte
{
    /// <summary>Found and eligible; waits for the cap or the hourly limit (the carry-over queue).</summary>
    Pending = 1,

    /// <summary>A mail was put in the outbox. Final.</summary>
    Queued = 2,

    /// <summary>No mail will ever be sent for this pair and recipient. Final.</summary>
    Skipped = 3,
}

/// <summary>Why a notice was skipped. The numbers are stored and never change.</summary>
public enum MatchSkipReason : byte
{
    /// <summary>The pair existed when the feature went live (no mail flood on deployment).</summary>
    Baseline = 1,

    /// <summary>A side is not an active, visible listing of different authors.</summary>
    NotEligible = 2,

    /// <summary>The recipient's address is not verified.</summary>
    RecipientUnverified = 3,

    /// <summary>The recipient's account was erased.</summary>
    RecipientErased = 4,

    /// <summary>The recipient switched the AI-match e-mails off.</summary>
    OptedOut = 5,

    /// <summary>The recipient dismissed the counterpart.</summary>
    Dismissed = 6,

    /// <summary>The recipient's listing has a chip match; the chip mail comes first.</summary>
    ChipHold = 7,

    /// <summary>The pair is no longer strong.</summary>
    NoLongerStrong = 8,

    /// <summary>The notice waited longer than the carry age.</summary>
    Expired = 9,
}

/// <summary>
/// One row of the match-mail ledger (<c>main.MatchNotices</c>, FEAT-025, ADR-0037): the pair (recipient's listing, counterpart listing, source) and
/// what became of it. Ids and small codes only - never an address, a title, a chip number or a score text. The unique key of the pair is the
/// "mailed once, ever" rule; a pair is judged once when it is found (an ineligible side is <see cref="MatchNoticeState.Skipped"/> then and never revived).
/// </summary>
public sealed class MatchNotice
{
    // For EF Core.
    private MatchNotice()
    {
    }

    private MatchNotice(Guid id, Guid listingId, Guid counterpartListingId, Guid recipientUserId, MatchNoticeSource source, int? scorePercent, DateTimeOffset detectedAt)
    {
        if (id == Guid.Empty || listingId == Guid.Empty || counterpartListingId == Guid.Empty || recipientUserId == Guid.Empty)
        {
            throw new ArgumentException("An id must not be empty.");
        }

        if (listingId == counterpartListingId)
        {
            throw new ArgumentException("A listing cannot match itself.");
        }

        Id = id;
        ListingId = listingId;
        CounterpartListingId = counterpartListingId;
        RecipientUserId = recipientUserId;
        Source = source;
        ScorePercent = ValidScore(source, scorePercent);
        DetectedAt = detectedAt;
        State = MatchNoticeState.Pending;
    }

    public Guid Id { get; private set; }

    /// <summary>The recipient's own listing.</summary>
    public Guid ListingId { get; private set; }

    public Guid CounterpartListingId { get; private set; }

    /// <summary>The author of <see cref="ListingId"/> (denormalised: an author never changes).</summary>
    public Guid RecipientUserId { get; private set; }

    public MatchNoticeSource Source { get; private set; }

    public MatchNoticeState State { get; private set; }

    public MatchSkipReason? SkipReason { get; private set; }

    /// <summary>The whole percentage the match card shows (AI); <see langword="null"/> for a chip match.</summary>
    public int? ScorePercent { get; private set; }

    public DateTimeOffset DetectedAt { get; private set; }

    public DateTimeOffset? QueuedAt { get; private set; }

    /// <summary>When the notice was queued or skipped.</summary>
    public DateTimeOffset? DecidedAt { get; private set; }

    /// <summary>A found pair that is eligible: waits in the queue.</summary>
    public static MatchNotice DetectedPending(Guid id, Guid listingId, Guid counterpartListingId, Guid recipientUserId, MatchNoticeSource source, int? scorePercent, DateTimeOffset detectedAt) =>
        new(id, listingId, counterpartListingId, recipientUserId, source, scorePercent, detectedAt);

    /// <summary>A found pair that is not eligible now: recorded as skipped at once and never revived.</summary>
    public static MatchNotice DetectedSkipped(Guid id, Guid listingId, Guid counterpartListingId, Guid recipientUserId, MatchNoticeSource source, int? scorePercent, MatchSkipReason reason, DateTimeOffset detectedAt)
    {
        var notice = DetectedPending(id, listingId, counterpartListingId, recipientUserId, source, scorePercent, detectedAt);
        notice.Skip(reason, detectedAt);
        return notice;
    }

    /// <summary>Records the mail as queued.</summary>
    /// <exception cref="InvalidOperationException">The notice is not pending.</exception>
    public void Queue(DateTimeOffset now)
    {
        EnsurePending();
        State = MatchNoticeState.Queued;
        QueuedAt = now;
        DecidedAt = now;
    }

    /// <summary>Decides that no mail will be sent.</summary>
    /// <exception cref="InvalidOperationException">The notice is not pending (a queued notice cannot be skipped, a skipped one is final).</exception>
    public void Skip(MatchSkipReason reason, DateTimeOffset now)
    {
        if (!Enum.IsDefined(reason))
        {
            throw new ArgumentOutOfRangeException(nameof(reason), reason, "Unknown skip reason.");
        }

        EnsurePending();
        State = MatchNoticeState.Skipped;
        SkipReason = reason;
        DecidedAt = now;
    }

    /// <summary>A pending AI notice whose pair is no longer strong: skipped with <see cref="MatchSkipReason.NoLongerStrong"/>.</summary>
    public void Lapse(DateTimeOffset now) => Skip(MatchSkipReason.NoLongerStrong, now);

    /// <summary>Remembers the latest shown percentage of a pending AI notice.</summary>
    public void UpdateScore(int scorePercent)
    {
        EnsurePending();
        ScorePercent = ValidScore(Source, scorePercent);
    }

    private void EnsurePending()
    {
        if (State != MatchNoticeState.Pending)
        {
            throw new InvalidOperationException("The match notice is already decided.");
        }
    }

    private static int? ValidScore(MatchNoticeSource source, int? percent)
    {
        if (!Enum.IsDefined(source))
        {
            throw new ArgumentOutOfRangeException(nameof(source), source, "Unknown source.");
        }

        if (percent is < 0 or > 100)
        {
            throw new ArgumentOutOfRangeException(nameof(percent), percent, "A percentage is 0 to 100.");
        }

        return source == MatchNoticeSource.Chip ? null : percent;
    }
}
