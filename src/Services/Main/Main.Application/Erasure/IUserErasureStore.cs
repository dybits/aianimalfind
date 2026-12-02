namespace Main.Application.Erasure;

/// <summary>An Active listing with a chip, as the erasure needs it for the chip fan-out. The chip is never logged or counted.</summary>
public sealed record ErasedChipListing(Guid Id, Main.Domain.Listings.ListingType Type, string ChipNumber)
{
    /// <inheritdoc />
    public override string ToString() => $"ErasedChipListing {{ Id = {Id}, Type = {Type} }}";
}

/// <summary>
/// The data steps of an account erasure (FEAT-010), a Main-owned port so the handler is unit-testable without a database. Every
/// method works inside the open unit of work and is idempotent: a repeated or retried call finds nothing left to change. The
/// implementation deletes with set-based statements, so the order the handler calls them in is the order the foreign keys need
/// (contact requests, then reports, then listings).
/// </summary>
public interface IUserErasureStore
{
    /// <summary>Turns the author into a tombstone (creates it when Main never saw the user). Saved by the unit of work's save.</summary>
    Task UpsertErasedAuthorAsync(Guid userId, DateTimeOffset now, CancellationToken cancellationToken);

    /// <summary>The ids of every listing of the author, soft-deleted ones included.</summary>
    Task<IReadOnlyList<Guid>> GetListingIdsAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>
    /// The distinct ids of the people whose Open contact requests ask this user (as author): they are told, without listing data, that the
    /// request is not accepted (FEAT-011). Read before the requests are deleted.
    /// </summary>
    Task<IReadOnlyList<Guid>> GetRequestersOfOpenRequestsAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>
    /// Deletes every contact request in which the user is the requester or the author, or whose target is one of the user's listings; the
    /// attachments and the e-mails queued for those requests go with them (FEAT-011). Returns the number of requests.
    /// </summary>
    Task<int> DeleteContactRequestsAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>Deletes every e-mail row with the user as recipient or counterpart, the permanently failed ones too (FEAT-011, SEC-011-03). Returns the number of rows.</summary>
    Task<int> DeletePendingEmailsAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>
    /// Queues the neutral "not accepted" e-mail (no listing data) for each requester. Saved by the unit of work's save; call it after
    /// <see cref="DeletePendingEmailsAsync"/> so the new rows are not removed with the old ones. Returns the number of rows.
    /// </summary>
    Task<int> QueueNeutralNotAcceptedAsync(IReadOnlyCollection<Guid> requesterIds, DateTimeOffset now, CancellationToken cancellationToken);

    /// <summary>Deletes the reports (by anyone) about the author's listings. Returns the number of rows.</summary>
    Task<int> DeleteReportsOfAuthorListingsAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>Deletes the outbox rows of <c>ListingStateChangedV1</c> that name one of the listings (the listings are gone, so the rows have nothing to deliver). Returns the number of rows.</summary>
    Task<int> DeleteListingStateMessagesAsync(IReadOnlyCollection<Guid> listingIds, CancellationToken cancellationToken);

    /// <summary>The Active, not deleted listings of the author that carry a chip (FEAT-017); the chip is only a fan-out key and is never logged.</summary>
    Task<IReadOnlyList<ErasedChipListing>> GetActiveChipListingsAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>Deletes the match data of the listings (FEAT-017): the dismissals made on them or about them, the seen markers and the AI signal rows. Returns the number of rows.</summary>
    Task<int> DeleteMatchDataAsync(IReadOnlyCollection<Guid> listingIds, CancellationToken cancellationToken);

    /// <summary>Hard-deletes every listing of the author (the photo rows go with them) and the author's rows of the creation ledger (FEAT-028). Returns the number of listing rows.</summary>
    Task<int> DeleteListingsAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>Removes the free-text comment of the reports the user filed on other listings.</summary>
    Task NullReporterCommentsAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>Removes the email snapshot from the moderation actions the user took.</summary>
    Task NullActorEmailsAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>Adds one pending photo-folder erasure per listing (skipping ids that already have one). Saved by the unit of work's save.</summary>
    Task AddFolderErasuresAsync(IReadOnlyCollection<Guid> listingIds, DateTimeOffset now, CancellationToken cancellationToken);
}
