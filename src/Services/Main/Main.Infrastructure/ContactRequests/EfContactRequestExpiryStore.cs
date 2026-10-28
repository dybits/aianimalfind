using Main.Application.ContactRequests.Expiry;
using Main.Domain.ContactRequests;
using Main.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Main.Infrastructure.ContactRequests;

/// <summary>
/// The reads and deletes of the expiry worker over EF Core (FEAT-011, Gate 2 Q3). Ids and times only; the due read and the earliest
/// expiry use the filtered index of Open requests. The purge is set-based and relies on the cascades of the request (attachments and
/// e-mail rows). The query builders are internal so unit tests can pin their shape; running them is a manual check.
/// </summary>
internal sealed class EfContactRequestExpiryStore(MainDbContext db) : IContactRequestExpiryStore
{
    public async Task<IReadOnlyList<DueRequest>> GetDueAsync(DateTimeOffset now, int max, CancellationToken cancellationToken) =>
        await Due(now, max).ToListAsync(cancellationToken);

    public Task<DateTimeOffset?> GetEarliestOpenExpiryAsync(CancellationToken cancellationToken) =>
        db.ContactRequests.AsNoTracking()
            .Where(request => request.Status == ContactRequestStatus.Open)
            .MinAsync(request => (DateTimeOffset?)request.ExpiresAt, cancellationToken);

    public async Task<DateTimeOffset?> GetOldestPurgeableAsync(CancellationToken cancellationToken)
    {
        var closed = await OldestClosed().MinAsync(closedAt => closedAt, cancellationToken);
        var failed = await OldestFailed().MinAsync(failedAt => failedAt, cancellationToken);
        return closed is null ? failed : failed is null ? closed : closed < failed ? closed : failed;
    }

    public Task<int> PurgeFinishedAsync(DateTimeOffset closedBefore, CancellationToken cancellationToken) =>
        FinishedNotAccepted(closedBefore).ExecuteDeleteAsync(cancellationToken);

    public Task<int> PurgeFailedMailsAsync(DateTimeOffset failedBefore, CancellationToken cancellationToken) =>
        FailedMails(failedBefore).ExecuteDeleteAsync(cancellationToken);

    /// <summary>The closing times of Declined, Expired and Cancelled requests (what the purge removes by age).</summary>
    internal IQueryable<DateTimeOffset?> OldestClosed() =>
        db.ContactRequests.AsNoTracking()
            .Where(request => request.Status == ContactRequestStatus.Declined || request.Status == ContactRequestStatus.Expired || request.Status == ContactRequestStatus.Cancelled)
            .Select(request => request.ClosedAt);

    /// <summary>The failure times of failed e-mail rows other than ContactAccepted.</summary>
    internal IQueryable<DateTimeOffset?> OldestFailed() =>
        db.EmailOutbox.AsNoTracking()
            .Where(mail => mail.FailedAt != null && mail.Kind != Main.Domain.Email.EmailKind.ContactAccepted)
            .Select(mail => mail.FailedAt);

    /// <summary>Requests stored as Open whose expiry time has come, oldest expiry first.</summary>
    internal IQueryable<DueRequest> Due(DateTimeOffset now, int max) =>
        db.ContactRequests.AsNoTracking()
            .Where(request => request.Status == ContactRequestStatus.Open && request.ExpiresAt <= now)
            .OrderBy(request => request.ExpiresAt)
            .Take(max)
            .Select(request => new DueRequest(request.Id, request.RequesterId));

    /// <summary>
    /// Declined, Expired and Cancelled requests closed before the given time. Accepted requests are the consent record and are never
    /// part of it; an Open request has no closing time.
    /// </summary>
    internal IQueryable<ContactRequest> FinishedNotAccepted(DateTimeOffset closedBefore) =>
        db.ContactRequests.Where(request =>
            (request.Status == ContactRequestStatus.Declined || request.Status == ContactRequestStatus.Expired || request.Status == ContactRequestStatus.Cancelled)
            && request.ClosedAt < closedBefore);

    /// <summary>E-mail rows that failed for good before the given time, except ContactAccepted rows: they belong to Accepted requests, which are never purged by age, and a failed one must keep reading as Failed.</summary>
    internal IQueryable<Main.Domain.Email.EmailOutboxItem> FailedMails(DateTimeOffset failedBefore) =>
        db.EmailOutbox.Where(mail => mail.FailedAt != null && mail.FailedAt < failedBefore
            && mail.Kind != Main.Domain.Email.EmailKind.ContactAccepted);
}
