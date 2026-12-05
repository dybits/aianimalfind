using Main.Domain.Email;

namespace Main.Application.Email;

/// <summary>An outbox row the dispatcher took (ids only).</summary>
/// <param name="Id">The row key.</param>
/// <param name="MessageId">The stable message id.</param>
/// <param name="Kind">What the e-mail says.</param>
/// <param name="RecipientUserId">The user the e-mail goes to.</param>
/// <param name="CounterpartUserId">For <see cref="EmailKind.ContactAccepted"/>: the user whose address the e-mail names.</param>
/// <param name="ContactRequestId">The contact request the e-mail is about, or <see langword="null"/>.</param>
/// <param name="Attempts">How many sends failed so far.</param>
/// <param name="CreatedAt">When the row was queued.</param>
/// <param name="LeaseUntil">The end of the lease this dispatcher took; the follow-up calls only succeed while this is still the lease on the row.</param>
/// <param name="MatchNoticeId">For the match kinds: the match notice the e-mail is about (FEAT-025), otherwise <see langword="null"/>.</param>
public sealed record DueEmail(
    long Id,
    Guid MessageId,
    EmailKind Kind,
    Guid RecipientUserId,
    Guid? CounterpartUserId,
    Guid? ContactRequestId,
    int Attempts,
    DateTimeOffset CreatedAt,
    DateTimeOffset LeaseUntil = default,
    Guid? MatchNoticeId = null);

/// <summary>How much e-mail work is waiting (for the gauges, the log line and the next wake-up).</summary>
/// <param name="Pending">Rows still being retried (permanently failed rows are not counted).</param>
/// <param name="Oldest">When the oldest pending row was queued, or <see langword="null"/>.</param>
/// <param name="EarliestWake">The earliest time any pending row can be taken (its next attempt or the end of its lease, whichever is later), or <see langword="null"/>.</param>
public sealed record EmailOutboxSummary(int Pending, DateTimeOffset? Oldest, DateTimeOffset? EarliestWake);

/// <summary>
/// The e-mail outbox (<c>main.EmailOutbox</c>), each call one short statement outside any unit of work. Rows hold ids only. Used by the
/// dispatcher; the producers (contact requests, erasure) write the rows inside their own transactions.
/// </summary>
public interface IEmailOutboxStore
{
    /// <summary>
    /// Takes up to <paramref name="max"/> due rows for <paramref name="lease"/>: ContactAccepted first, then oldest first. A row another
    /// dispatcher holds, a row not yet due and a permanently failed row are not returned. Taking is a conditional update, so two dispatchers never get the same row.
    /// </summary>
    Task<IReadOnlyList<DueEmail>> ClaimDueAsync(DateTimeOffset now, TimeSpan lease, int max, CancellationToken cancellationToken);

    /// <summary>
    /// Deletes the row (sent, or dropped because it can no longer be sent) - but only while <paramref name="leaseUntil"/> is still the lease on the row.
    /// <see langword="false"/> means the lease was lost (it ran out and the row was taken again, or an erasure removed it): nothing was changed. The same holds for the three calls below.
    /// </summary>
    Task<bool> CompleteAsync(long id, DateTimeOffset leaseUntil, CancellationToken cancellationToken);

    /// <summary>The provider asked to slow down: next attempt at <paramref name="nextAttemptAt"/>, no failure counted, lease released.</summary>
    Task<bool> PostponeAsync(long id, DateTimeOffset leaseUntil, DateTimeOffset nextAttemptAt, CancellationToken cancellationToken);

    /// <summary>A send failed but may work later: counts the attempt, stores the code, next attempt at <paramref name="nextAttemptAt"/>, lease released.</summary>
    Task<bool> RecordFailureAsync(long id, DateTimeOffset leaseUntil, DateTimeOffset nextAttemptAt, string code, CancellationToken cancellationToken);

    /// <summary>The e-mail can never be sent: keeps the row as a record with <paramref name="code"/> and the time, never retried.</summary>
    Task<bool> MarkPermanentlyFailedAsync(long id, DateTimeOffset leaseUntil, DateTimeOffset now, string code, CancellationToken cancellationToken);

    /// <summary>The pending count, the oldest queued row and the earliest time a row can be taken.</summary>
    Task<EmailOutboxSummary> GetSummaryAsync(CancellationToken cancellationToken);
}

/// <summary>Finds the e-mail address of a user at send time.</summary>
public interface IEmailAddressLookup
{
    /// <summary>
    /// The current address from <c>main.Authors</c>, or <see langword="null"/> when the author is unknown or erased (a tombstone has
    /// no address) - the mail is then not sent.
    /// </summary>
    Task<string?> FindAddressAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>
    /// True when <b>every</b> given user is a live account with an address right now. Asked once more just before a
    /// <see cref="Main.Domain.Email.EmailKind.ContactAccepted"/> mail is handed to the provider (it names the other person's address), so an
    /// erasure that committed after the addresses were read still stops the mail. The remaining window is the provider round-trip (ADR-0023).
    /// </summary>
    Task<bool> AreAllLiveAsync(IReadOnlyCollection<Guid> userIds, CancellationToken cancellationToken);
}

/// <summary>What an e-mail about a contact request says about its listing (read at send time, never stored in the outbox).</summary>
/// <param name="ListingTitle">The public title of the target listing.</param>
/// <param name="ExpiresAt">When the request expires (the author's deadline).</param>
/// <param name="Origin">Where the request came from; a match confirmation gets its own wording (FEAT-029, ADR-0040).</param>
/// <param name="TargetType">The type of the target listing (Lost or Found); the match wording says "your pet" or "their pet" by it.</param>
public sealed record EmailContext(
    string ListingTitle,
    DateTimeOffset ExpiresAt,
    Main.Domain.ContactRequests.ContactRequestOrigin Origin = Main.Domain.ContactRequests.ContactRequestOrigin.ListingContact,
    Main.Domain.Listings.ListingType TargetType = Main.Domain.Listings.ListingType.Lost);

/// <summary>Finds the listing data an e-mail about a contact request needs.</summary>
public interface IEmailContextLookup
{
    /// <summary>
    /// The context of the request, or <see langword="null"/> when the mail no longer fits the request - it is then dropped, not sent: the
    /// request or its listing is gone, or the request is no longer in the state the kind announces (<see cref="EmailKind.ContactRequested"/>
    /// needs an Open request that is not past its expiry and a target that is Active; <see cref="EmailKind.ContactAccepted"/> needs an Accepted one).
    /// </summary>
    Task<EmailContext?> FindAsync(Guid contactRequestId, EmailKind kind, CancellationToken cancellationToken);
}

/// <summary>
/// What a match e-mail says (FEAT-025, read at send time): the recipient's own listing (id for the link, its generated title) and only the public
/// facts of the counterpart - type, species and the public approximate area. By construction there is no member for the counterpart's title, id, chip
/// number, coordinates, author or score.
/// </summary>
/// <param name="ListingId">The recipient's own listing (the link target).</param>
/// <param name="OwnTitle">The recipient's own listing title (generated from type, species and area).</param>
/// <param name="CounterpartType">Lost or Found.</param>
/// <param name="CounterpartSpecies">The counterpart's species.</param>
/// <param name="AreaText">The counterpart's approximate area as the public detail shows it.</param>
public sealed record MatchMailContext(Guid ListingId, string OwnTitle, Main.Domain.Listings.ListingType CounterpartType, Main.Domain.Listings.Species CounterpartSpecies, string AreaText);

/// <summary>The context of a match mail and the facts the eligibility rules need at send time.</summary>
public sealed record MatchMailLookup(MatchMailContext Context, Main.Application.MatchEmails.PairFacts Facts);

/// <summary>Finds what a match e-mail needs at send time (FEAT-025).</summary>
public interface IMatchMailContextLookup
{
    /// <summary>The context and facts of the notice, or <see langword="null"/> when the notice or a listing is gone (the mail is dropped).</summary>
    Task<MatchMailLookup?> FindAsync(Guid matchNoticeId, CancellationToken cancellationToken);
}

/// <summary>One pass of the e-mail dispatcher: sends what is due and allowed, and says when the next pass is due.</summary>
public interface IEmailDispatchPass
{
    /// <summary>Runs one pass. Returns when the next pass is due, or <see langword="null"/> when nothing is pending (the dispatcher then waits for a signal only).</summary>
    Task<DateTimeOffset?> RunPassAsync(CancellationToken cancellationToken);
}

/// <summary>Wakes the e-mail dispatcher when a producer has queued a mail (the dispatcher sleeps while nothing is pending, so a paused database is not woken).</summary>
public interface IEmailDispatchSignal
{
    /// <summary>Tells the dispatcher there is new work. Call it after the transaction that queued the mail committed. Never blocks.</summary>
    void Notify();
}

/// <summary>
/// Queues e-mails inside the producer's own transaction (FEAT-011, ADR-0023): the row is written by the next unit-of-work save, together
/// with the change that caused it. It holds ids only; the dispatcher reads the address when it sends. After the commit the producer calls
/// <see cref="IEmailDispatchSignal.Notify"/>.
/// </summary>
public interface IEmailOutboxWriter
{
    /// <summary>Adds one row for the next save. <see cref="Main.Domain.Email.EmailKind.ContactAccepted"/> needs a counterpart; no other kind may have one.</summary>
    void Queue(Main.Domain.Email.EmailKind kind, Guid recipientUserId, Guid? counterpartUserId, Guid? contactRequestId, DateTimeOffset now);

    /// <summary>Adds one match e-mail row (<see cref="Main.Domain.Email.EmailKind.MatchChip"/> or <see cref="Main.Domain.Email.EmailKind.MatchAi"/>) for the next save (FEAT-025).</summary>
    void QueueMatch(Main.Domain.Email.EmailKind kind, Guid matchNoticeId, Guid recipientUserId, DateTimeOffset now);

    /// <summary>Adds the retention warning row of one author for the next save (FEAT-028): ids only, one pending row per author (a second one violates the unique index).</summary>
    void QueueRetentionWarning(Guid recipientUserId, DateTimeOffset now);
}
