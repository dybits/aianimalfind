namespace Main.Domain.Email;

/// <summary>
/// One e-mail still to send (<c>main.EmailOutbox</c>, FEAT-011, ADR-0023). The row holds <b>ids only</b> - the kind, the recipient's
/// user id, the counterpart's user id and the contact request id - and never an address, a subject or a text: the dispatcher reads the
/// address from <c>main.Authors</c> at send time, so an erased account (a tombstone without e-mail) can never be mailed and nothing
/// personal sits in the queue. A sent row is deleted; a permanently failed row stays with <see cref="FailedAt"/> and a short code.
/// </summary>
public sealed class EmailOutboxItem
{
    /// <summary>The longest failure code that is stored (a code only, never a provider message).</summary>
    public const int MaxFailureLength = 64;

    // For EF Core.
    private EmailOutboxItem()
    {
    }

    private EmailOutboxItem(Guid messageId, EmailKind kind, Guid recipientUserId, Guid? counterpartUserId, Guid? contactRequestId, Guid? matchNoticeId, DateTimeOffset now)
    {
        MatchNoticeId = matchNoticeId;
        MessageId = messageId;
        Kind = kind;
        RecipientUserId = recipientUserId;
        CounterpartUserId = counterpartUserId;
        ContactRequestId = contactRequestId;
        CreatedAt = now;
        NextAttemptAt = now;
    }

    /// <summary>The table key (identity); 0 until the row is saved.</summary>
    public long Id { get; private set; }

    /// <summary>A stable id of the message: the provider operation id and the pickup file name, so a repeated send is recognisable.</summary>
    public Guid MessageId { get; private set; }

    public EmailKind Kind { get; private set; }

    /// <summary>The user the mail goes to; the address is looked up in <c>Authors</c> when it is sent.</summary>
    public Guid RecipientUserId { get; private set; }

    /// <summary>For <see cref="EmailKind.ContactAccepted"/>: the user whose address the mail discloses (and sets as <c>Reply-To</c>); otherwise <see langword="null"/>.</summary>
    public Guid? CounterpartUserId { get; private set; }

    /// <summary>The contact request the mail is about (listing title and link); <see langword="null"/> for a mail without listing data.</summary>
    public Guid? ContactRequestId { get; private set; }

    /// <summary>For the match kinds (<see cref="EmailKind.MatchChip"/>, <see cref="EmailKind.MatchAi"/>): the match notice the mail is about; otherwise <see langword="null"/>.</summary>
    public Guid? MatchNoticeId { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    /// <summary>How many sends failed so far (throttled answers do not count).</summary>
    public int Attempts { get; private set; }

    /// <summary>When the next send is due.</summary>
    public DateTimeOffset NextAttemptAt { get; private set; }

    /// <summary>While a dispatcher works on the row: until when it holds it. A crashed dispatcher's lease simply runs out.</summary>
    public DateTimeOffset? LockedUntil { get; private set; }

    /// <summary>When the row failed for good; <see langword="null"/> while it is still being retried.</summary>
    public DateTimeOffset? FailedAt { get; private set; }

    /// <summary>A short code of the last failure (at most <see cref="MaxFailureLength"/> characters); never an address or a provider message.</summary>
    public string? LastFailure { get; private set; }

    /// <summary>Queues a mail. <see cref="EmailKind.ContactAccepted"/> needs a counterpart; no other kind may have one.</summary>
    public static EmailOutboxItem Create(
        Guid messageId,
        EmailKind kind,
        Guid recipientUserId,
        Guid? counterpartUserId,
        Guid? contactRequestId,
        DateTimeOffset now)
    {
        if (messageId == Guid.Empty)
        {
            throw new ArgumentException("The message id must not be empty.", nameof(messageId));
        }

        if (!Enum.IsDefined(kind))
        {
            throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown e-mail kind.");
        }

        if (recipientUserId == Guid.Empty)
        {
            throw new ArgumentException("The recipient must not be empty.", nameof(recipientUserId));
        }

        if (IsMatchKind(kind))
        {
            throw new ArgumentException("A match e-mail is created with CreateMatch.", nameof(kind));
        }

        if (kind == EmailKind.ListingRetentionWarning)
        {
            throw new ArgumentException("A retention warning is created with CreateRetentionWarning.", nameof(kind));
        }

        if (counterpartUserId == Guid.Empty || contactRequestId == Guid.Empty)
        {
            throw new ArgumentException("An optional id must be null or not empty.");
        }

        if ((kind == EmailKind.ContactAccepted) != counterpartUserId.HasValue)
        {
            throw new ArgumentException("Only a ContactAccepted e-mail has a counterpart, and it needs one.", nameof(counterpartUserId));
        }

        if (kind != EmailKind.ContactNotAcceptedNeutral && contactRequestId is null)
        {
            throw new ArgumentException("This e-mail kind is about a contact request.", nameof(contactRequestId));
        }

        return new EmailOutboxItem(messageId, kind, recipientUserId, counterpartUserId, contactRequestId, null, now);
    }

    /// <summary><see langword="true"/> for <see cref="EmailKind.MatchChip"/> and <see cref="EmailKind.MatchAi"/>.</summary>
    public static bool IsMatchKind(EmailKind kind) => kind is EmailKind.MatchChip or EmailKind.MatchAi;

    /// <summary>Queues a match e-mail (FEAT-025): needs a match notice, never has a counterpart user or a contact request.</summary>
    public static EmailOutboxItem CreateMatch(Guid messageId, EmailKind kind, Guid matchNoticeId, Guid recipientUserId, DateTimeOffset now)
    {
        if (messageId == Guid.Empty)
        {
            throw new ArgumentException("The message id must not be empty.", nameof(messageId));
        }

        if (!IsMatchKind(kind))
        {
            throw new ArgumentOutOfRangeException(nameof(kind), kind, "Not a match e-mail kind.");
        }

        if (matchNoticeId == Guid.Empty)
        {
            throw new ArgumentException("The match notice id must not be empty.", nameof(matchNoticeId));
        }

        if (recipientUserId == Guid.Empty)
        {
            throw new ArgumentException("The recipient must not be empty.", nameof(recipientUserId));
        }

        return new EmailOutboxItem(messageId, kind, recipientUserId, null, null, matchNoticeId, now);
    }

    /// <summary>
    /// Queues the retention warning of one author (FEAT-028): no counterpart, no contact request, no match notice - the row names only the recipient. The database allows one pending
    /// warning per author (filtered unique index), so a second one is refused until the first was sent or failed for good.
    /// </summary>
    public static EmailOutboxItem CreateRetentionWarning(Guid messageId, Guid recipientUserId, DateTimeOffset now)
    {
        if (messageId == Guid.Empty)
        {
            throw new ArgumentException("The message id must not be empty.", nameof(messageId));
        }

        if (recipientUserId == Guid.Empty)
        {
            throw new ArgumentException("The recipient must not be empty.", nameof(recipientUserId));
        }

        return new EmailOutboxItem(messageId, EmailKind.ListingRetentionWarning, recipientUserId, null, null, null, now);
    }

    /// <summary><see langword="true"/> when a dispatcher may take the row now: not failed for good, due, and not leased by another.</summary>
    public bool IsDue(DateTimeOffset now) =>
        FailedAt is null && NextAttemptAt <= now && (LockedUntil is null || LockedUntil <= now);

    /// <summary>Takes the row for a send until <paramref name="until"/>.</summary>
    /// <exception cref="InvalidOperationException">The row failed for good.</exception>
    public void Lease(DateTimeOffset until)
    {
        EnsureNotFailed();
        LockedUntil = until;
    }

    /// <summary>A send did not work but may later: counts the attempt, schedules the next one, releases the lease.</summary>
    /// <exception cref="InvalidOperationException">The row failed for good.</exception>
    public void MarkAttemptFailed(DateTimeOffset nextAttemptAt, string code)
    {
        EnsureNotFailed();
        Attempts++;
        NextAttemptAt = nextAttemptAt;
        LockedUntil = null;
        LastFailure = Capped(code);
    }

    /// <summary>The provider asked to slow down: schedules the next attempt without counting a failure, releases the lease.</summary>
    /// <exception cref="InvalidOperationException">The row failed for good.</exception>
    public void Postpone(DateTimeOffset nextAttemptAt)
    {
        EnsureNotFailed();
        NextAttemptAt = nextAttemptAt;
        LockedUntil = null;
    }

    /// <summary>The mail can never be sent: counts the attempt, keeps the row as a record, never retries it.</summary>
    /// <exception cref="InvalidOperationException">The row already failed for good.</exception>
    public void MarkPermanentlyFailed(DateTimeOffset now, string code)
    {
        EnsureNotFailed();
        Attempts++;
        FailedAt = now;
        LockedUntil = null;
        LastFailure = Capped(code);
    }

    /// <summary>The failure code as it is stored: trimmed and at most <see cref="MaxFailureLength"/> characters.</summary>
    public static string Capped(string code)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(code);

        var trimmed = code.Trim();
        return trimmed.Length <= MaxFailureLength ? trimmed : trimmed[..MaxFailureLength];
    }

    private void EnsureNotFailed()
    {
        if (FailedAt is not null)
        {
            throw new InvalidOperationException("The e-mail already failed for good.");
        }
    }
}
