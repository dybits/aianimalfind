using AiAnalysis.Application;
using AiAnalysis.Application.Abstractions;
using AiAnalysis.Domain;
using Microsoft.EntityFrameworkCore;

namespace AiAnalysis.Infrastructure.Persistence;

/// <summary>
/// EF Core implementation of <see cref="IAiRepository"/> and <see cref="IUnitOfWork"/>. Aggregates are tracked and written by
/// <see cref="SaveChangesAsync"/>; leases and counters are single atomic SQL statements, so parallel invocations cannot overshoot a cap or
/// run one listing's chain twice. The SQL is verified by the manual live session; the logic around it is unit-tested through the ports.
/// </summary>
internal sealed class EfAiRepository(AiDbContext db, TimeProvider time) : IAiRepository, IUnitOfWork
{
    private static readonly TimeSpan _window = TimeSpan.FromHours(24);

    public Task SaveChangesAsync(CancellationToken cancellationToken) => db.SaveChangesAsync(cancellationToken);

    public void ResetTracking() => db.ChangeTracker.Clear();

    public Task<AiListing?> GetListingAsync(Guid listingId, CancellationToken cancellationToken) =>
        db.Listings
            .Include(listing => listing.Photos)
            .Include(listing => listing.Traits!).ThenInclude(traits => traits.Colours)
            .Include(listing => listing.Embedding)
            .Include(listing => listing.Context)
            .Include(listing => listing.Work)
            .AsSplitQuery()
            .FirstOrDefaultAsync(listing => listing.ListingId == listingId, cancellationToken);

    public void AddListing(AiListing listing)
    {
        ArgumentNullException.ThrowIfNull(listing);

        db.Listings.Add(listing);
    }

    public async Task DeleteListingAsync(Guid listingId, CancellationToken cancellationToken)
    {
        // The pairs of both sides first (their foreign keys are NoAction), then the listing; photos, steps, traits, colours, embedding and work
        // rows go with it through the cascading foreign keys.
        await PairsOf(listingId).ExecuteDeleteAsync(cancellationToken);
        await db.Listings.Where(listing => listing.ListingId == listingId).ExecuteDeleteAsync(cancellationToken);
        db.ChangeTracker.Clear();
    }

    /// <summary>The pairs a listing is in, on either side (internal so a test can translate it and pin that the delete uses it).</summary>
    internal IQueryable<MatchCandidate> PairsOf(Guid listingId) =>
        db.MatchCandidates.Where(pair => pair.LostListingId == listingId || pair.FoundListingId == listingId);

    public async Task<IReadOnlyList<PhotoStep>> GetStepsAsync(Guid listingId, CancellationToken cancellationToken) =>
        await db.PhotoSteps
            .AsNoTracking()
            .Where(step => db.Photos.Any(photo => photo.PhotoId == step.PhotoId && photo.ListingId == listingId))
            .ToListAsync(cancellationToken);

    public void AddStep(PhotoStep photoStep)
    {
        ArgumentNullException.ThrowIfNull(photoStep);

        db.PhotoSteps.Add(photoStep);
    }

    public async Task DeleteStepAsync(PhotoStep photoStep, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(photoStep);

        var id = photoStep.Id;
        await db.PhotoSteps.Where(step => step.Id == id).ExecuteDeleteAsync(cancellationToken);
    }

    public async Task<bool> HasUnfinishedWorkAsync(Guid listingId, long sourceVersion, CancellationToken cancellationToken)
    {
        var work = await db.ListingWork.AsNoTracking()
            .Where(row => row.ListingId == listingId)
            .Select(row => new { row.RequestedVersion, row.ProcessedVersion })
            .FirstOrDefaultAsync(cancellationToken);
        return work is null || work.RequestedVersion > work.ProcessedVersion || sourceVersion > work.ProcessedVersion;
    }

    public Task RequestVersionAsync(Guid listingId, long version, CancellationToken cancellationToken) =>
        db.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE [ai].[ListingWork] SET [RequestedVersion] = CASE WHEN [RequestedVersion] < {version} THEN {version} ELSE [RequestedVersion] END WHERE [ListingId] = {listingId}",
            cancellationToken);

    public async Task<bool> TryAcquireLeaseAsync(Guid listingId, Guid owner, DateTimeOffset now, TimeSpan duration, CancellationToken cancellationToken)
    {
        var until = now + duration;
        var rows = await db.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE [ai].[ListingWork] SET [LeaseOwner] = {owner}, [LeaseUntil] = {until} WHERE [ListingId] = {listingId} AND ([LeaseUntil] IS NULL OR [LeaseUntil] < {now})",
            cancellationToken);
        return rows == 1;
    }

    public Task RenewLeaseAsync(Guid listingId, Guid owner, DateTimeOffset now, TimeSpan duration, CancellationToken cancellationToken)
    {
        var until = now + duration;
        return db.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE [ai].[ListingWork] SET [LeaseUntil] = {until} WHERE [ListingId] = {listingId} AND [LeaseOwner] = {owner}",
            cancellationToken);
    }

    public async Task<long> GetRequestedVersionAsync(Guid listingId, CancellationToken cancellationToken) =>
        await db.ListingWork.AsNoTracking()
            .Where(work => work.ListingId == listingId)
            .Select(work => work.RequestedVersion)
            .FirstOrDefaultAsync(cancellationToken);

    public async Task<bool> TryReleaseLeaseAsync(Guid listingId, Guid owner, long processedVersion, CancellationToken cancellationToken)
    {
        var rows = await db.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE [ai].[ListingWork] SET [ProcessedVersion] = {processedVersion}, [LeaseOwner] = NULL, [LeaseUntil] = NULL WHERE [ListingId] = {listingId} AND [LeaseOwner] = {owner} AND [RequestedVersion] <= {processedVersion}",
            cancellationToken);
        return rows == 1;
    }

    public Task AbandonLeaseAsync(Guid listingId, Guid owner, CancellationToken cancellationToken) =>
        db.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE [ai].[ListingWork] SET [LeaseOwner] = NULL, [LeaseUntil] = NULL WHERE [ListingId] = {listingId} AND [LeaseOwner] = {owner}",
            cancellationToken);

    public async Task<bool> TryReserveClaudeCallAsync(DateOnly day, int cap, CancellationToken cancellationToken)
    {
        await EnsureDayAsync(day, cancellationToken);
        var date = day.ToDateTime(TimeOnly.MinValue);
        var rows = await db.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE [ai].[DailyUsage] SET [ClaudeCalls] = [ClaudeCalls] + 1 WHERE [Day] = {date} AND [ClaudeCalls] < {cap}",
            cancellationToken);
        return rows == 1;
    }

    public async Task AddClaudeUsageAsync(DateOnly day, StepUsage usage, CancellationToken cancellationToken)
    {
        await EnsureDayAsync(day, cancellationToken);
        var date = day.ToDateTime(TimeOnly.MinValue);
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE [ai].[DailyUsage] SET [InputTokens] = [InputTokens] + {(long)usage.InputTokens}, [OutputTokens] = [OutputTokens] + {(long)usage.OutputTokens}, [CacheReadTokens] = [CacheReadTokens] + {(long)usage.CacheReadTokens}, [CostMicroUsd] = [CostMicroUsd] + {usage.CostMicroUsd} WHERE [Day] = {date}",
            cancellationToken);
    }

    public async Task<DailyUsageSnapshot> GetDailyUsageAsync(DateOnly day, CancellationToken cancellationToken)
    {
        var usage = await db.DailyUsage.AsNoTracking().Where(row => row.Day == day).Select(row => new { row.ClaudeCalls, row.CostMicroUsd }).FirstOrDefaultAsync(cancellationToken);
        return usage is null ? default : new DailyUsageSnapshot(usage.ClaudeCalls, usage.CostMicroUsd);
    }

    public async Task AddEmbeddingCallAsync(DateOnly day, CancellationToken cancellationToken)
    {
        await EnsureDayAsync(day, cancellationToken);
        var date = day.ToDateTime(TimeOnly.MinValue);
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE [ai].[DailyUsage] SET [EmbeddingCalls] = [EmbeddingCalls] + 1 WHERE [Day] = {date}",
            cancellationToken);
    }

    public async Task<bool> TryReserveAuthorCallAsync(byte[] authorRef, DateTimeOffset now, int cap, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(authorRef);

        var since = now - _window;

        // Rows that left the window are of no use any more.
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"DELETE FROM [ai].[AuthorCalls] WHERE [AuthorRef] = {authorRef} AND [CreatedAt] <= {since}",
            cancellationToken);

        // Count and insert in one statement; the range lock (UPDLOCK, HOLDLOCK) makes two parallel reservations of one author queue up.
        var rows = await db.Database.ExecuteSqlInterpolatedAsync(
            $"INSERT INTO [ai].[AuthorCalls] ([AuthorRef], [CreatedAt]) SELECT {authorRef}, {now} WHERE (SELECT COUNT(*) FROM [ai].[AuthorCalls] WITH (UPDLOCK, HOLDLOCK) WHERE [AuthorRef] = {authorRef} AND [CreatedAt] > {since}) < {cap}",
            cancellationToken);
        return rows == 1;
    }

    public async Task<int> DeleteAuthorCallsAsync(byte[] authorRef, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(authorRef);

        return await db.Database.ExecuteSqlInterpolatedAsync(
            $"DELETE FROM [ai].[AuthorCalls] WHERE [AuthorRef] = {authorRef}",
            cancellationToken);
    }

    public Task ReleaseAuthorCallAsync(byte[] authorRef, DateTimeOffset reservedAt, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(authorRef);

        return db.Database.ExecuteSqlInterpolatedAsync(
            $"DELETE TOP (1) FROM [ai].[AuthorCalls] WHERE [AuthorRef] = {authorRef} AND [CreatedAt] = {reservedAt}",
            cancellationToken);
    }

    public async Task<DateTimeOffset?> GetOldestAuthorCallAsync(byte[] authorRef, DateTimeOffset since, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(authorRef);

        return await db.AuthorCalls.AsNoTracking()
            .Where(call => call.AuthorRef == authorRef && call.CreatedAt > since)
            .MinAsync(call => (DateTimeOffset?)call.CreatedAt, cancellationToken);
    }

    public async Task AddExtraCallsAsync(DateOnly day, byte[] authorRef, DateTimeOffset now, int extra, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(authorRef);
        if (extra <= 0)
        {
            return;
        }

        await EnsureDayAsync(day, cancellationToken);
        var date = day.ToDateTime(TimeOnly.MinValue);
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE [ai].[DailyUsage] SET [ClaudeCalls] = [ClaudeCalls] + {extra} WHERE [Day] = {date}",
            cancellationToken);
        for (var index = 0; index < extra; index++)
        {
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"INSERT INTO [ai].[AuthorCalls] ([AuthorRef], [CreatedAt]) VALUES ({authorRef}, {now})",
                cancellationToken);
        }
    }

    public async Task<IReadOnlyList<Guid>> GetPurgeDueAsync(DateTimeOffset now, CancellationToken cancellationToken) =>
        await db.Listings.AsNoTracking()
            .Where(listing => listing.PurgeAfter != null && listing.PurgeAfter <= now)
            .Select(listing => listing.ListingId)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<RescoreListing>> GetRescoreListingsAsync(Guid? after, int take, CancellationToken cancellationToken)
    {
        var query = db.Listings.AsNoTracking().Where(listing => listing.Status == AiListingStatus.Active);
        if (after is { } cursor)
        {
            // Guid.CompareTo is translated to the database's own uniqueidentifier order, the same one OrderBy uses.
            query = query.Where(listing => listing.ListingId.CompareTo(cursor) > 0);
        }

        return await query
            .OrderBy(listing => listing.ListingId)
            .Take(take)
            .Select(listing => new RescoreListing(listing.ListingId, listing.Embedding != null ? listing.Embedding.ModelId : null))
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<Guid>> GetResumableAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        var waiting = await (from photo in db.Photos.AsNoTracking()
                             join listing in db.Listings.AsNoTracking() on photo.ListingId equals listing.ListingId
                             where listing.Status == AiListingStatus.Active
                                 && !listing.AnalysisHeld
                                 && (photo.State == PhotoState.Pending
                                     || ((photo.State == PhotoState.Deferred || photo.State == PhotoState.Failed) && photo.DeferredUntil != null && photo.DeferredUntil <= now))
                             select new { listing.ListingId, Since = photo.DeferredUntil ?? listing.StatusSince })
            .ToListAsync(cancellationToken);

        // A run that failed or whose owner crashed: a version was requested (or stored) but never processed, and no live lease holds it.
        var unfinished = await (from listing in db.Listings.AsNoTracking()
                                join work in db.ListingWork.AsNoTracking() on listing.ListingId equals work.ListingId
                                where listing.Status == AiListingStatus.Active
                                    && (work.RequestedVersion > work.ProcessedVersion || listing.SourceVersion > work.ProcessedVersion)
                                    && (work.LeaseUntil == null || work.LeaseUntil < now)
                                select new { listing.ListingId, Since = listing.StatusSince })
            .ToListAsync(cancellationToken);

        // A context step (ADR-0026) that was deferred by a cap or an outage, or failed transiently, and is due now.
        var contextDue = await db.Listings.AsNoTracking()
            .Where(listing => listing.Status == AiListingStatus.Active && listing.ContextDueAt != null && listing.ContextDueAt <= now)
            .Select(listing => new { listing.ListingId, Since = listing.ContextDueAt!.Value })
            .ToListAsync(cancellationToken);

        // Oldest first: the photo that has waited longest is served first.
        return [.. waiting.Concat(unfinished).Concat(contextDue).GroupBy(row => row.ListingId).OrderBy(group => group.Min(row => row.Since)).Select(group => group.Key)];
    }

    public async Task<DateTimeOffset?> GetNextDueAsync(CancellationToken cancellationToken)
    {
        var deferred = await db.Photos.AsNoTracking()
            .Where(photo => (photo.State == PhotoState.Deferred || photo.State == PhotoState.Failed) && photo.DeferredUntil != null
                && !db.Listings.Any(listing => listing.ListingId == photo.ListingId && listing.AnalysisHeld))
            .MinAsync(photo => photo.DeferredUntil, cancellationToken);
        var purge = await db.Listings.AsNoTracking()
            .Where(listing => listing.PurgeAfter != null)
            .MinAsync(listing => listing.PurgeAfter, cancellationToken);
        var contextDue = await db.Listings.AsNoTracking()
            .Where(listing => listing.Status == AiListingStatus.Active && listing.ContextDueAt != null)
            .MinAsync(listing => listing.ContextDueAt, cancellationToken);
        var pending = await db.Photos.AsNoTracking()
            .AnyAsync(photo => photo.State == PhotoState.Pending && db.Listings.Any(listing => listing.ListingId == photo.ListingId && listing.Status == AiListingStatus.Active && !listing.AnalysisHeld), cancellationToken)
            || await (from listing in db.Listings.AsNoTracking()
                      join work in db.ListingWork.AsNoTracking() on listing.ListingId equals work.ListingId
                      where listing.Status == AiListingStatus.Active
                          && (work.RequestedVersion > work.ProcessedVersion || listing.SourceVersion > work.ProcessedVersion)
                      select listing.ListingId).AnyAsync(cancellationToken);

        DateTimeOffset?[] candidates = [deferred, purge, contextDue, pending ? DailySchedule.NextRun(time.GetUtcNow()) : null];
        return candidates.Where(value => value is not null).Min();
    }

    // The row of a day is created on first use; two parallel invocations cannot create it twice (HOLDLOCK serialises the check and the insert).
    private async Task EnsureDayAsync(DateOnly day, CancellationToken cancellationToken)
    {
        var date = day.ToDateTime(TimeOnly.MinValue);
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"MERGE [ai].[DailyUsage] WITH (HOLDLOCK) AS target USING (SELECT {date} AS [Day]) AS source ON target.[Day] = source.[Day] WHEN NOT MATCHED THEN INSERT ([Day], [ClaudeCalls], [EmbeddingCalls], [InputTokens], [OutputTokens], [CacheReadTokens], [CostMicroUsd]) VALUES (source.[Day], 0, 0, 0, 0, 0, 0);",
            cancellationToken);
    }
}
