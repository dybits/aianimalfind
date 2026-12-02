using Main.Application.Abstractions;
using Main.Application.Email;
using Main.Application.Listings.Delete;
using Main.Application.Observability;
using Main.Domain;
using Main.Domain.Listings;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Main.Application.Listings.Retention;

/// <summary>One pass of the purge and retention worker (FEAT-028); a port so the worker is unit-testable without a database.</summary>
public interface IListingRetentionPass
{
    /// <summary>Runs one pass and returns what it did.</summary>
    Task<RetentionPassResult> RunAsync(CancellationToken cancellationToken);
}

/// <summary>What one retention pass did (counts only).</summary>
/// <param name="DatesInitialised">Legacy Closed listings that got a deletion date.</param>
/// <param name="Warned">Authors a warning e-mail was queued for.</param>
/// <param name="Deleted">Listings the retention rule soft-deleted.</param>
/// <param name="Failed">Retention deletes that failed (they are tried again by the next pass).</param>
/// <param name="Purge">What the purge phase did.</param>
public sealed record RetentionPassResult(int DatesInitialised, int Warned, int Deleted, int Failed, PurgePassResult Purge);

/// <summary>
/// The retention pass (FEAT-028, ADR-0039): <b>(1)</b> gives Closed listings without a date one (release + <see cref="RetentionOptions.LegacyFloor"/> at the earliest), <b>(2)</b> queues one
/// warning e-mail per author whose listings are within seven days of their date (verified addresses only), <b>(3)</b> soft-deletes the listings whose date is reached and which the rule
/// allows (<see cref="ListingRetention.IsDeletable"/>: Closed, date reached, and either warned or the author cannot be mailed), through the same <see cref="ListingDeletion"/> the
/// author's delete uses, and <b>(4)</b> runs the purge, which deletes the rows for good. There is no endpoint that starts it. A listing is never deleted early: the date is checked again inside the
/// deleting transaction, so a reopen wins over a delete in flight, and a second run finds nothing left to do. A failure in phases 1-3 is logged by type and never stops the purge.
/// </summary>
public sealed class RetentionPass(
    IRetentionStore store,
    IUnitOfWork unitOfWork,
    IListingRepository listings,
    IEmailOutboxWriter mails,
    IEmailDispatchSignal mailSignal,
    ListingDeletion deletion,
    IListingStateSignal stateSignal,
    IListingPurgePass purge,
    IOptions<RetentionOptions> options,
    TimeProvider time,
    MainMetrics metrics,
    ILogger<RetentionPass> logger) : IListingRetentionPass
{
    public async Task<RetentionPassResult> RunAsync(CancellationToken cancellationToken)
    {
        var limits = options.Value;
        var startedAt = time.GetTimestamp();

        var initialised = await SafelyAsync(() => InitialiseDatesAsync(limits, startedAt, cancellationToken));
        var warned = await SafelyAsync(() => QueueWarningsAsync(limits, cancellationToken));
        var (deleted, failed) = await DeleteDueAsync(limits, startedAt, cancellationToken);

        // The purge always runs: it also finishes what the author deleted and what waited while the service was down.
        var purged = await purge.RunAsync(cancellationToken);

        await RefreshGaugesAsync(cancellationToken);
        var elapsedMs = (long)time.GetElapsedTime(startedAt).TotalMilliseconds;
        MainLog.RetentionPassDone(logger, initialised, warned, deleted, failed, elapsedMs);
        return new RetentionPassResult(initialised, warned, deleted, failed, purged);
    }

    private async Task<int> SafelyAsync(Func<Task<int>> phase)
    {
        try
        {
            return await phase();
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            MainLog.DataAccessFailed(logger, exception.GetType().Name);
            return 0;
        }
    }

    private async Task<int> InitialiseDatesAsync(RetentionOptions limits, long startedAt, CancellationToken cancellationToken)
    {
        var total = 0;
        while (time.GetElapsedTime(startedAt) < limits.MaxPassDuration)
        {
            var now = time.GetUtcNow();
            var count = 0;
            try
            {
                await unitOfWork.RunAsync(
                    async token =>
                    {
                        count = 0;
                        var batch = await store.GetClosedWithoutDateAsync(limits.MaxPurgesPerPass, token);
                        foreach (var listing in batch)
                        {
                            if (listing.InitRetention(now, limits.LegacyFloor))
                            {
                                count++;
                            }
                        }

                        if (count == 0)
                        {
                            return false;
                        }

                        await unitOfWork.SaveChangesAsync(token);
                        return true;
                    },
                    cancellationToken);
            }
            catch (ListingConcurrencyException)
            {
                // Someone changed one of the listings meanwhile (a reopen, an edit): the next pass looks again.
                break;
            }

            if (count == 0)
            {
                break;
            }

            total += count;
            if (count < limits.MaxPurgesPerPass)
            {
                break;
            }
        }

        if (total > 0)
        {
            MainLog.RetentionDatesInitialised(logger, total);
        }

        return total;
    }

    private async Task<int> QueueWarningsAsync(RetentionOptions limits, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var authors = await store.GetAuthorsToWarnAsync(now, limits.MaxWarningsQueuedPerPass, cancellationToken);
        var queued = 0;

        foreach (var author in authors)
        {
            try
            {
                // One transaction per author: the unique index allows one pending warning each, so a parallel pass can only make this one a no-op.
                await unitOfWork.RunAsync(
                    async token =>
                    {
                        mails.QueueRetentionWarning(author.AuthorId, now);
                        await unitOfWork.SaveChangesAsync(token);
                        return true;
                    },
                    cancellationToken);
            }
            catch (UniqueConstraintViolationException)
            {
                continue;
            }

            queued++;
            metrics.RetentionWarningQueued();
            MainLog.RetentionWarningQueued(logger, author.AuthorId, author.Listings);
        }

        if (queued > 0)
        {
            mailSignal.Notify();
        }

        return queued;
    }

    private async Task<(int Deleted, int Failed)> DeleteDueAsync(RetentionOptions limits, long startedAt, CancellationToken cancellationToken)
    {
        IReadOnlyList<Guid> due;
        try
        {
            due = await store.GetDueListingIdsAsync(time.GetUtcNow(), limits.MaxPurgesPerPass, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            MainLog.DataAccessFailed(logger, exception.GetType().Name);
            return (0, 0);
        }

        var deleted = 0;
        var failed = 0;
        foreach (var listingId in due)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (time.GetElapsedTime(startedAt) >= limits.MaxPassDuration)
            {
                MainLog.PurgePassCutOff(logger, limits.MaxPassDuration.TotalSeconds);
                break;
            }

            try
            {
                if (await DeleteOneAsync(listingId, cancellationToken) is { } path)
                {
                    deleted++;
                    metrics.RetentionDeleted(path);
                    MainLog.RetentionDeleted(logger, listingId, path);
                }
            }
            catch (ListingConcurrencyException)
            {
                // Changed since it was read (for example reopened): nothing is deleted, the next pass decides again.
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                failed++;
                MainLog.RetentionDeleteFailed(logger, listingId, exception.GetType().Name);
            }
        }

        if (deleted > 0)
        {
            stateSignal.Notify();
        }

        return (deleted, failed);
    }

    /// <summary>Deletes one due listing in its own transaction. The rule is evaluated again inside it; returns the path taken, or <see langword="null"/> when nothing was deleted.</summary>
    private async Task<RetentionDeletePath?> DeleteOneAsync(Guid listingId, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        RetentionDeletePath? path = null;
        var outcome = default(Main.Application.ContactRequests.ContactLifecycleOutcome);

        await unitOfWork.RunAsync(
            async token =>
            {
                path = null;
                outcome = default;

                var listing = await listings.GetForUpdateAsync(listingId, token);
                if (listing is null || listing.IsDeleted)
                {
                    return false;
                }

                var mailable = await store.IsAuthorMailableAsync(listing.AuthorId, token);
                if (!ListingRetention.IsDeletable(listing, now, mailable))
                {
                    return false;
                }

                outcome = await deletion.DeleteAsync(listing, now, token);
                await unitOfWork.SaveChangesAsync(token);
                path = mailable ? RetentionDeletePath.Notice : RetentionDeletePath.Unverified;
                return true;
            },
            cancellationToken);

        if (path is not null)
        {
            deletion.Committed(outcome);
        }

        return path;
    }

    private async Task RefreshGaugesAsync(CancellationToken cancellationToken)
    {
        try
        {
            var now = time.GetUtcNow();
            var backlog = await store.GetDueBacklogAsync(now, cancellationToken);
            metrics.SetRetentionBacklog(backlog.Due, backlog.OldestDueAt is { } oldest && now > oldest ? now - oldest : TimeSpan.Zero);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            MainLog.DataAccessFailed(logger, exception.GetType().Name);
        }
    }
}

/// <summary>How the retention rule came to delete a listing: after the warning (or its permanent failure), or because the author cannot be mailed.</summary>
public enum RetentionDeletePath
{
    /// <summary>The author's address is verified and the warning e-mail was sent (or failed for good), then the date passed.</summary>
    Notice,

    /// <summary>The author has no verified address (a listing from before publishing needed one): no e-mail was sent, the date shown on the listing passed.</summary>
    Unverified,
}
