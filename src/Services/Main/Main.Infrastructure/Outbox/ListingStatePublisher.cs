using Main.Application.Listings.ChipMatching;
using Main.Application.Observability;
using Main.Domain.Listings;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Main.Infrastructure.Outbox;

/// <summary>
/// One delivery pass of the listing state dispatcher (ADR-0016): for every listing with pending outbox rows, build the state document
/// from the listing's <b>current</b> row, write it with optimistic concurrency and mark the rows delivered. Several rows of one listing
/// produce one document. A failure leaves the rows pending; the pass is repeated after 1, 5 and 30 seconds, and after that the rows wait
/// for the next signal or the next start-up (there is no poller).
/// </summary>
internal sealed class ListingStatePublisher(
    IListingStateOutboxStore store,
    IListingStateWriter writer,
    IChipMatchQueries chipQueries,
    IOptions<ChipMatchingOptions> chipOptions,
    TimeProvider time,
    MainMetrics metrics,
    ILogger<ListingStatePublisher> logger) : IListingStatePass
{
    /// <summary>The waits before the second, third and fourth attempt of a pass.</summary>
    internal static readonly TimeSpan[] RetryDelays = [TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(30)];

    /// <summary>Runs a pass, repeating it on failure. Returns <see langword="true"/> when nothing is left pending.</summary>
    public async Task<bool> PublishPendingAsync(CancellationToken cancellationToken)
    {
        for (var attempt = 0; ; attempt++)
        {
            if (await TryPassAsync(cancellationToken))
            {
                return true;
            }

            if (attempt >= RetryDelays.Length)
            {
                OutboxLog.GaveUp(logger, attempt + 1);
                return false;
            }

            await Task.Delay(RetryDelays[attempt], time, cancellationToken);
        }
    }

    private void RecordAuthorText(Guid listingId, AuthorTextReport report)
    {
        foreach (var field in report.SentFields)
        {
            metrics.AuthorTextSent(field);
        }

        foreach (var field in report.FieldsEmptyAfterCleaning)
        {
            metrics.AuthorTextEmptyAfterCleaning(field);
        }

        metrics.AuthorTextRemoved("email", report.Removed.Email);
        metrics.AuthorTextRemoved("phone", report.Removed.Phone);
        metrics.AuthorTextRemoved("link", report.Removed.Link);
        metrics.AuthorTextRemoved("handle", report.Removed.Handle);
        if (report.FieldsSent > 0 || report.FieldsEmptyAfterCleaning.Count > 0)
        {
            OutboxLog.AuthorTextPrepared(logger, listingId, report.FieldsSent, report.Removed.Email, report.Removed.Phone, report.Removed.Link, report.Removed.Handle);
        }
    }

    /// <summary>
    /// Whether the listing has a live chip match (decision D2). Only an Active, not deleted listing with a chip key asks the database. A failing
    /// query fails the pass (the rows stay pending and the retries run): publishing "no hold" on a timeout would start a paid analysis.
    /// </summary>
    private async Task<bool> HasHoldAsync(Listing listing, CancellationToken cancellationToken) =>
        listing is { IsDeleted: false, Status: ListingStatus.Active }
        && ChipNumber.MatchKeyOf(listing.ChipNumber, chipOptions.Value.MinKeyLength) is not null
        && await chipQueries.HasLiveChipMatchAsync(listing.Id, cancellationToken);

    private async Task<bool> TryPassAsync(CancellationToken cancellationToken)
    {
        while (true)
        {
            IReadOnlyList<PendingListingState> pending;
            try
            {
                pending = await store.GetPendingAsync(cancellationToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                OutboxLog.PassFailed(logger, null, exception.GetType().Name);
                return false;
            }

            var allDelivered = true;
            foreach (var group in pending.GroupBy(row => row.Kind == PendingKind.Unreadable ? row.OutboxId : row.ListingId))
            {
                try
                {
                    await PublishListingAsync(group.Key, [.. group], cancellationToken);
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    OutboxLog.PassFailed(logger, group.Key, exception.GetType().Name);
                    allDelivered = false;
                }
            }

            // A full page may have left more rows behind: read again until a page is not full (a failure ends the pass, the retries repeat it).
            if (!allDelivered || pending.Count < IListingStateOutboxStore.PageSize)
            {
                return allDelivered;
            }
        }
    }

    private async Task PublishListingAsync(Guid listingId, List<PendingListingState> rows, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();

        if (rows.Any(row => row.Kind == PendingKind.Unreadable))
        {
            // The payload cannot be read, so the listing is unknown: close the rows (a loop would never end), say so once, log no payload.
            OutboxLog.UnreadableErasureRow(logger, rows.Count);
            metrics.ErasureRowUnreadable(rows.Count);
            await store.MarkDispatchedAsync([.. rows.Select(row => row.OutboxId)], now, cancellationToken);
            return;
        }

        if (rows.Any(row => row.Kind == PendingKind.Erased))
        {
            // ADR-0038: the listing row is gone; the tombstone is final and always written (a later state write is Stale by version). A failing
            // write throws and leaves every row pending.
            var tombstone = ListingStateDocumentBuilder.BuildErased(listingId, now);
            var written = await writer.WriteAsync(tombstone, cancellationToken);
            metrics.ErasureTombstoneWritten(written == ListingStateWriteResult.Written ? "written" : "stale");
            OutboxLog.ErasureTombstone(logger, listingId, written);
            await store.MarkDispatchedAsync([.. rows.Select(row => row.OutboxId)], now, cancellationToken);
            return;
        }

        if (rows.Any(row => row.Kind == PendingKind.Purged))
        {
            // ADR-0039: the listing row is gone. The purge tombstone is version-conditional: a stored erasure tombstone is newer (Stale) and stays. The state rows of the
            // same listing are closed with it (the purge deleted them anyway). A failing write throws and leaves every row pending.
            var purge = ListingStateDocumentBuilder.BuildPurged(listingId, now);
            var purgeResult = await writer.WriteAsync(purge, cancellationToken);
            metrics.PurgeTombstoneWritten(purgeResult == ListingStateWriteResult.Written ? "written" : "stale");
            OutboxLog.PurgeTombstone(logger, listingId, purgeResult);
            await store.MarkDispatchedAsync([.. rows.Select(row => row.OutboxId)], now, cancellationToken);
            return;
        }

        var listing = await store.GetListingAsync(listingId, cancellationToken);

        if (listing is not null)
        {
            var traceParent = rows.OrderByDescending(row => row.OccurredAt).Select(row => row.TraceParent).FirstOrDefault(value => value is not null);
            var signalVersion = await store.GetSignalVersionAsync(listingId, cancellationToken);
            var hold = await HasHoldAsync(listing, cancellationToken);
            var (document, report) = ListingStateDocumentBuilder.BuildWithReport(listing, signalVersion, hold, now, traceParent);
            if (document.AnalysisHold == true)
            {
                metrics.ChipHoldPublished();
            }

            RecordAuthorText(listingId, report);
            var result = await writer.WriteAsync(document, cancellationToken);
            OutboxLog.Written(logger, listingId, document.Version, result);
        }

        // A listing that does not exist (cannot happen: deletes are soft) has nothing to tell; its rows are closed so they do not wait for ever.
        await store.MarkDispatchedAsync([.. rows.Select(row => row.OutboxId)], now, cancellationToken);
    }
}

internal static partial class OutboxLog
{
    [LoggerMessage(EventId = 8705, Level = LogLevel.Information, Message = "Listing state document of {ListingId} at version {Version}: {Result}.")]
    public static partial void Written(ILogger logger, Guid listingId, long version, ListingStateWriteResult result);

    [LoggerMessage(EventId = 8706, Level = LogLevel.Warning, Message = "Delivering a listing state document failed (listing {ListingId}, {ExceptionType}); the outbox rows stay pending.")]
    public static partial void PassFailed(ILogger logger, Guid? listingId, string exceptionType);

    [LoggerMessage(EventId = 8707, Level = LogLevel.Error, Message = "Listing state documents could not be delivered after {Attempts} attempts; the rows wait for the next change or start-up.")]
    public static partial void GaveUp(ILogger logger, int attempts);

    [LoggerMessage(EventId = 8708, Level = LogLevel.Information, Message = "Erasure tombstone of {ListingId}: {Result}.")]
    public static partial void ErasureTombstone(ILogger logger, Guid listingId, ListingStateWriteResult result);

    [LoggerMessage(EventId = 8711, Level = LogLevel.Information, Message = "Purge tombstone of {ListingId}: {Result}.")]
    public static partial void PurgeTombstone(ILogger logger, Guid listingId, ListingStateWriteResult result);

    [LoggerMessage(EventId = 8709, Level = LogLevel.Warning, Message = "Listing state rows are still pending, next attempt in {Delay}.")]
    public static partial void Rearmed(ILogger logger, TimeSpan delay);

    [LoggerMessage(EventId = 8710, Level = LogLevel.Error, Message = "{Rows} erasure outbox row(s) could not be read and were closed; the AI data of those listings is not erased automatically.")]
    public static partial void UnreadableErasureRow(ILogger logger, int rows);

    [LoggerMessage(EventId = 8760, Level = LogLevel.Debug, Message = "Author text of {ListingId} prepared: {Fields} fields, removed {Email}/{Phone}/{Link}/{Handle} (e-mail/phone/link/handle).")]
    public static partial void AuthorTextPrepared(ILogger logger, Guid listingId, int fields, int email, int phone, int link, int handle);
}
