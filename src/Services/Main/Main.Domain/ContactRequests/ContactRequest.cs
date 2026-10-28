namespace Main.Domain.ContactRequests;

/// <summary>
/// A request to share e-mail addresses about a listing (FEAT-011, ADR-0022). The row is also the consent record (BR-8): the requester,
/// the consent version and <see cref="CreatedAt"/> (the requester's consent time), the author and <see cref="AcceptedAt"/> (the author's
/// consent time) and the listing. It holds no address: those stay in <c>Authors</c>.
/// <para>
/// Every transition works from <see cref="ContactRequestStatus.Open"/> only and returns whether it changed anything, so a repeated or
/// late call is a quiet no-op (an answer is final). A request that is still stored as Open after <see cref="ExpiresAt"/> is already
/// Expired for every reader (<see cref="EffectiveStatus"/>, BR-5); the transitions treat it that way and
/// <see cref="Expire"/> only stores what is already true.
/// </para>
/// </summary>
public sealed class ContactRequest
{
    /// <summary>The most listings a request may attach (BR-14); the configured limit is passed to <see cref="Create"/>.</summary>
    public const int DefaultMaxAttachments = 3;

    private readonly List<ContactRequestListing> _attachments = [];

    // For EF Core.
    private ContactRequest()
    {
    }

    public Guid Id { get; private set; }

    public ContactRequestOrigin Origin { get; private set; }

    public Guid TargetListingId { get; private set; }

    /// <summary>The author of the target listing at send time (a copy: the author of a listing never changes).</summary>
    public Guid AuthorId { get; private set; }

    public Guid RequesterId { get; private set; }

    public ContactRequestStatus Status { get; private set; }

    /// <summary>Set exactly when the status is <see cref="ContactRequestStatus.Cancelled"/>.</summary>
    public CancelReason? CancelReason { get; private set; }

    /// <summary>When the request was sent, which is when the requester gave consent.</summary>
    public DateTimeOffset CreatedAt { get; private set; }

    /// <summary>The version of the consent text the requester agreed to.</summary>
    public byte RequesterConsentVersion { get; private set; }

    /// <summary>The end of the author's time to answer (exclusive: at this minute the request is Expired).</summary>
    public DateTimeOffset ExpiresAt { get; private set; }

    /// <summary>When the request left Open (the expiry time for an Expired request); <see langword="null"/> while Open.</summary>
    public DateTimeOffset? ClosedAt { get; private set; }

    /// <summary>When the author agreed, which is the author's consent time; set exactly when the status is Accepted.</summary>
    public DateTimeOffset? AcceptedAt { get; private set; }

    /// <summary>The SQL <c>rowversion</c>: two changes at once cannot both be saved.</summary>
    public byte[] Version { get; private set; } = [];

    public IReadOnlyList<ContactRequestListing> Attachments => _attachments;

    /// <summary>
    /// Creates an Open request. Rules: consent version at least 1; one to <paramref name="maxAttachments"/> distinct attached listings
    /// (BR-14); the requester is not the author; it expires <paramref name="lifetime"/> after <paramref name="now"/>.
    /// </summary>
    /// <exception cref="DomainException">An attachment or consent rule is violated.</exception>
    public static ContactRequest Create(
        Guid id,
        ContactRequestOrigin origin,
        Guid targetListingId,
        Guid authorId,
        Guid requesterId,
        IReadOnlyList<Guid> attachedListingIds,
        byte consentVersion,
        DateTimeOffset now,
        TimeSpan lifetime,
        int maxAttachments = DefaultMaxAttachments)
    {
        ArgumentNullException.ThrowIfNull(attachedListingIds);

        if (id == Guid.Empty || targetListingId == Guid.Empty || authorId == Guid.Empty || requesterId == Guid.Empty)
        {
            throw new ArgumentException("A contact request needs real ids.");
        }

        if (authorId == requesterId)
        {
            throw new ArgumentException("A person cannot ask themselves for contact.", nameof(requesterId));
        }

        if (!Enum.IsDefined(origin))
        {
            throw new ArgumentOutOfRangeException(nameof(origin), origin, "Unknown origin.");
        }

        if (lifetime <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(lifetime), "The lifetime must be positive.");
        }

        Require(consentVersion >= 1, "consentVersion", DomainErrorCodes.ConsentVersionUnknown);
        Require(attachedListingIds.Count >= 1 && attachedListingIds.All(listingId => listingId != Guid.Empty), "attachments", DomainErrorCodes.AttachmentsRequired);
        Require(attachedListingIds.Count <= maxAttachments, "attachments", DomainErrorCodes.AttachmentsTooMany);
        Require(attachedListingIds.Distinct().Count() == attachedListingIds.Count, "attachments", DomainErrorCodes.AttachmentsDuplicate);

        var request = new ContactRequest
        {
            Id = id,
            Origin = origin,
            TargetListingId = targetListingId,
            AuthorId = authorId,
            RequesterId = requesterId,
            Status = ContactRequestStatus.Open,
            CreatedAt = now,
            RequesterConsentVersion = consentVersion,
            ExpiresAt = now + lifetime,
        };

        for (var index = 0; index < attachedListingIds.Count; index++)
        {
            request._attachments.Add(new ContactRequestListing(id, attachedListingIds[index], (byte)index));
        }

        return request;
    }

    /// <summary>The status every reader sees: an Open request past its expiry is Expired, to the minute (BR-5).</summary>
    public ContactRequestStatus EffectiveStatus(DateTimeOffset now) =>
        Status == ContactRequestStatus.Open && now >= ExpiresAt ? ContactRequestStatus.Expired : Status;

    /// <summary>True when the request is still waiting for an answer at <paramref name="now"/>.</summary>
    public bool IsOpenAt(DateTimeOffset now) => EffectiveStatus(now) == ContactRequestStatus.Open;

    /// <summary>The author agrees. <see langword="false"/> (nothing changed) when the request is not Open at <paramref name="now"/>.</summary>
    public bool Accept(DateTimeOffset now)
    {
        if (!IsOpenAt(now))
        {
            return false;
        }

        Status = ContactRequestStatus.Accepted;
        AcceptedAt = now;
        ClosedAt = now;
        return true;
    }

    /// <summary>The author says no. <see langword="false"/> (nothing changed) when the request is not Open at <paramref name="now"/>.</summary>
    public bool Decline(DateTimeOffset now)
    {
        if (!IsOpenAt(now))
        {
            return false;
        }

        Status = ContactRequestStatus.Declined;
        ClosedAt = now;
        return true;
    }

    /// <summary>
    /// Stores the expiry of a request that is stored as Open and whose time has come; <see cref="ClosedAt"/> is the expiry time itself, so
    /// it does not matter who stores it or when. <see langword="false"/> when it is not Open or not yet due.
    /// </summary>
    public bool Expire(DateTimeOffset now)
    {
        if (Status != ContactRequestStatus.Open || now < ExpiresAt)
        {
            return false;
        }

        Status = ContactRequestStatus.Expired;
        ClosedAt = ExpiresAt;
        return true;
    }

    /// <summary>Ends the request before an answer. <see langword="false"/> (nothing changed) when the request is not Open at <paramref name="now"/>.</summary>
    public bool Cancel(CancelReason reason, DateTimeOffset now)
    {
        if (!Enum.IsDefined(reason))
        {
            throw new ArgumentOutOfRangeException(nameof(reason), reason, "Unknown cancel reason.");
        }

        if (!IsOpenAt(now))
        {
            return false;
        }

        Status = ContactRequestStatus.Cancelled;
        CancelReason = reason;
        ClosedAt = now;
        return true;
    }

    /// <summary>The requester withdraws the request (A5): a cancellation with reason <see cref="ContactRequests.CancelReason.Withdrawn"/>.</summary>
    public bool Withdraw(DateTimeOffset now) => Cancel(ContactRequests.CancelReason.Withdrawn, now);

    private static void Require(bool condition, string field, string code)
    {
        if (!condition)
        {
            throw new DomainException(field, code);
        }
    }
}
