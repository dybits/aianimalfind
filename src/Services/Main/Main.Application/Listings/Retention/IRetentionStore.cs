using Main.Domain.Listings;

namespace Main.Application.Listings.Retention;

/// <summary>
/// The reads of the retention pass (FEAT-028, ADR-0039): which Closed listings have no deletion date yet, which authors must be warned, which listings are due and whether an
/// author can be mailed. A Main-owned port so the pass is unit-testable without a database. The queries are served by the filtered index <c>IX_Listings_RetentionDue</c>.
/// </summary>
public interface IRetentionStore
{
    /// <summary>Closed, not deleted listings without a deletion date (closed before the retention feature existed), tracked so the pass can give them one; at most <paramref name="max"/>.</summary>
    Task<IReadOnlyList<Listing>> GetClosedWithoutDateAsync(int max, CancellationToken cancellationToken);

    /// <summary>
    /// The authors that need a warning e-mail now: they have a Closed, not deleted listing that is not warned yet and whose deletion date is at most seven days away (or past), their
    /// address is verified (Main's snapshot) and they are not erased, and no warning waits for them in the outbox. At most <paramref name="max"/>, with how many listings are in the window.
    /// </summary>
    Task<IReadOnlyList<AuthorToWarn>> GetAuthorsToWarnAsync(DateTimeOffset now, int max, CancellationToken cancellationToken);

    /// <summary>The ids of Closed, not deleted listings whose date is reached and which the rule may delete (warned, or the author cannot be mailed), oldest date first; at most <paramref name="max"/>.</summary>
    Task<IReadOnlyList<Guid>> GetDueListingIdsAsync(DateTimeOffset now, int max, CancellationToken cancellationToken);

    /// <summary>True when the author has a verified address (Main's snapshot) and is not erased: a warning e-mail can reach them.</summary>
    Task<bool> IsAuthorMailableAsync(Guid authorId, CancellationToken cancellationToken);

    /// <summary>How many Closed listings are past their date and not deleted yet, and the oldest date among them (for the gauges).</summary>
    Task<RetentionBacklog> GetDueBacklogAsync(DateTimeOffset now, CancellationToken cancellationToken);
}

/// <summary>An author who needs a warning e-mail.</summary>
/// <param name="AuthorId">The author's user id.</param>
/// <param name="Listings">How many of their listings are in the warning window.</param>
public sealed record AuthorToWarn(Guid AuthorId, int Listings);

/// <summary>The listings that are past their deletion date.</summary>
/// <param name="Due">How many.</param>
/// <param name="OldestDueAt">The oldest date among them; <see langword="null"/> when none is due.</param>
public sealed record RetentionBacklog(int Due, DateTimeOffset? OldestDueAt);
