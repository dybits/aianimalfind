namespace Main.Application.Erasure;

/// <summary>
/// The data steps of an account erasure (FEAT-010), a Main-owned port so the handler is unit-testable without a database. Every
/// method works inside the open unit of work and is idempotent: a repeated or retried call finds nothing left to change. The
/// implementation deletes with set-based statements, so the order the handler calls them in is the order the foreign keys need
/// (reports, then listings).
/// </summary>
public interface IUserErasureStore
{
    /// <summary>Turns the author into a tombstone (creates it when Main never saw the user). Saved by the unit of work's save.</summary>
    Task UpsertErasedAuthorAsync(Guid userId, DateTimeOffset now, CancellationToken cancellationToken);

    /// <summary>The ids of every listing of the author, soft-deleted ones included.</summary>
    Task<IReadOnlyList<Guid>> GetListingIdsAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>Deletes the reports (by anyone) about the author's listings. Returns the number of rows.</summary>
    Task<int> DeleteReportsOfAuthorListingsAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>Deletes the outbox rows of <c>PhotoUploadedV1</c> that name one of the listings (they hold the exact point). Returns the number of rows.</summary>
    Task<int> DeletePhotoUploadedMessagesAsync(IReadOnlyCollection<Guid> listingIds, CancellationToken cancellationToken);

    /// <summary>Hard-deletes every listing of the author (the photo rows go with them). Returns the number of rows.</summary>
    Task<int> DeleteListingsAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>Removes the free-text comment of the reports the user filed on other listings.</summary>
    Task NullReporterCommentsAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>Removes the email snapshot from the moderation actions the user took.</summary>
    Task NullActorEmailsAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>Adds one pending photo-folder erasure per listing (skipping ids that already have one). Saved by the unit of work's save.</summary>
    Task AddFolderErasuresAsync(IReadOnlyCollection<Guid> listingIds, DateTimeOffset now, CancellationToken cancellationToken);
}
