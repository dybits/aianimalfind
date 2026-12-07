using AiAnalysis.Application.Abstractions;
using AiAnalysis.Domain;

namespace AiAnalysis.UnitTests.TestSupport;

/// <summary>
/// An in-memory stand-in for the AI database: it keeps the aggregates, the steps, the leases and the counters the way the SQL does (atomic
/// reservation, lease only when free, release only when no newer version was requested). Not a mock of a DbContext - the real SQL is a manual check.
/// </summary>
internal sealed class FakeAiRepository : IAiRepository, IUnitOfWork
{
    private readonly Dictionary<Guid, AiListing> _listings = [];
    private readonly Dictionary<Guid, long> _requested = [];
    private readonly Dictionary<Guid, (Guid Owner, DateTimeOffset Until)> _leases = [];

    public List<PhotoStep> Steps { get; } = [];

    public Dictionary<DateOnly, int> ClaudeCalls { get; } = [];

    public Dictionary<DateOnly, int> EmbeddingCalls { get; } = [];

    public Dictionary<DateOnly, long> CostMicroUsd { get; } = [];

    public Dictionary<Guid, long> Processed { get; } = [];

    public int Saves { get; private set; }

    /// <summary>How often the tracked state was dropped (the runner does it at the start of every cycle).</summary>
    public int Resets { get; private set; }

    /// <summary>The counted calls of the authors (they survive the deletion of a listing, like the table).</summary>
    public List<(string Author, DateTimeOffset At)> AuthorCalls { get; } = [];

    public int Abandoned { get; private set; }

    /// <summary>When set, the next call to <see cref="TryReleaseLeaseAsync"/> reports that a newer version was requested (and requests one).</summary>
    public int ReleaseDeniedTimes { get; set; }

    public IReadOnlyDictionary<Guid, AiListing> Listings => _listings;

    public void Seed(AiListing listing, long requested = 0)
    {
        _listings[listing.ListingId] = listing;
        _requested[listing.ListingId] = requested;
    }

    public void HoldLease(Guid listingId, DateTimeOffset until) => _leases[listingId] = (Guid.NewGuid(), until);

    public void AddSeededStep(PhotoStep step) => Steps.Add(step);

    public Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        Saves++;

        // The foreign keys cascade: the steps of a photo that no listing has any more are gone.
        var photoIds = _listings.Values.SelectMany(listing => listing.Photos).Select(photo => photo.PhotoId).ToHashSet();
        Steps.RemoveAll(step => !photoIds.Contains(step.PhotoId));
        return Task.CompletedTask;
    }

    public void ResetTracking() => Resets++;

    public Task<AiListing?> GetListingAsync(Guid listingId, CancellationToken cancellationToken) =>
        Task.FromResult(_listings.GetValueOrDefault(listingId));

    public void AddListing(AiListing listing) => _listings[listing.ListingId] = listing;

    public Task DeleteListingAsync(Guid listingId, CancellationToken cancellationToken)
    {
        if (_listings.Remove(listingId, out var listing))
        {
            var photoIds = listing.Photos.Select(photo => photo.PhotoId).ToHashSet();
            Steps.RemoveAll(step => photoIds.Contains(step.PhotoId));
        }

        _requested.Remove(listingId);
        _leases.Remove(listingId);
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<PhotoStep>> GetStepsAsync(Guid listingId, CancellationToken cancellationToken)
    {
        var photoIds = _listings.TryGetValue(listingId, out var listing) ? listing.Photos.Select(photo => photo.PhotoId).ToHashSet() : [];
        return Task.FromResult<IReadOnlyList<PhotoStep>>([.. Steps.Where(step => photoIds.Contains(step.PhotoId))]);
    }

    public void AddStep(PhotoStep photoStep)
    {
        // The real table has a unique index on these four columns; a second row with the same key fails on SaveChanges.
        var duplicate = Steps.Exists(step => step.PhotoId == photoStep.PhotoId
            && step.ChainKey.AsSpan().SequenceEqual(photoStep.ChainKey)
            && step.PromptVersion == photoStep.PromptVersion
            && step.ModelId == photoStep.ModelId);
        if (duplicate)
        {
            throw new InvalidOperationException("UX_PhotoSteps_PhotoId_ChainKey_PromptVersion_ModelId violated.");
        }

        Steps.Add(photoStep);
    }

    public Task DeleteStepAsync(PhotoStep photoStep, CancellationToken cancellationToken)
    {
        Steps.Remove(photoStep);
        return Task.CompletedTask;
    }

    public Task<bool> HasUnfinishedWorkAsync(Guid listingId, long sourceVersion, CancellationToken cancellationToken) =>
        Task.FromResult(IsUnfinished(listingId, sourceVersion));

    private bool IsUnfinished(Guid listingId, long sourceVersion)
    {
        if (!_requested.ContainsKey(listingId) && !Processed.ContainsKey(listingId))
        {
            return true;
        }

        var processed = Processed.GetValueOrDefault(listingId);
        return _requested.GetValueOrDefault(listingId) > processed || sourceVersion > processed;
    }

    public Task RequestVersionAsync(Guid listingId, long version, CancellationToken cancellationToken)
    {
        _requested[listingId] = Math.Max(_requested.GetValueOrDefault(listingId), version);
        return Task.CompletedTask;
    }

    public Task<bool> TryAcquireLeaseAsync(Guid listingId, Guid owner, DateTimeOffset now, TimeSpan duration, CancellationToken cancellationToken)
    {
        if (_leases.TryGetValue(listingId, out var lease) && lease.Until >= now)
        {
            return Task.FromResult(false);
        }

        _leases[listingId] = (owner, now + duration);
        return Task.FromResult(true);
    }

    public Task RenewLeaseAsync(Guid listingId, Guid owner, DateTimeOffset now, TimeSpan duration, CancellationToken cancellationToken)
    {
        if (_leases.TryGetValue(listingId, out var lease) && lease.Owner == owner)
        {
            _leases[listingId] = (owner, now + duration);
        }

        return Task.CompletedTask;
    }

    public Task<long> GetRequestedVersionAsync(Guid listingId, CancellationToken cancellationToken) =>
        Task.FromResult(_requested.GetValueOrDefault(listingId));

    public Task<bool> TryReleaseLeaseAsync(Guid listingId, Guid owner, long processedVersion, CancellationToken cancellationToken)
    {
        if (ReleaseDeniedTimes > 0)
        {
            ReleaseDeniedTimes--;
            _requested[listingId] = processedVersion + 1;
            return Task.FromResult(false);
        }

        if (_requested.GetValueOrDefault(listingId) > processedVersion)
        {
            return Task.FromResult(false);
        }

        Processed[listingId] = processedVersion;
        _leases.Remove(listingId);
        return Task.FromResult(true);
    }

    public Task AbandonLeaseAsync(Guid listingId, Guid owner, CancellationToken cancellationToken)
    {
        Abandoned++;
        _leases.Remove(listingId);
        return Task.CompletedTask;
    }

    public Task<bool> TryReserveClaudeCallAsync(DateOnly day, int cap, CancellationToken cancellationToken)
    {
        var used = ClaudeCalls.GetValueOrDefault(day);
        if (used >= cap)
        {
            return Task.FromResult(false);
        }

        ClaudeCalls[day] = used + 1;
        return Task.FromResult(true);
    }

    public Task AddClaudeUsageAsync(DateOnly day, StepUsage usage, CancellationToken cancellationToken)
    {
        CostMicroUsd[day] = CostMicroUsd.GetValueOrDefault(day) + usage.CostMicroUsd;
        return Task.CompletedTask;
    }

    public Task<DailyUsageSnapshot> GetDailyUsageAsync(DateOnly day, CancellationToken cancellationToken) =>
        Task.FromResult(new DailyUsageSnapshot(ClaudeCalls.GetValueOrDefault(day), CostMicroUsd.GetValueOrDefault(day)));

    public Task AddEmbeddingCallAsync(DateOnly day, CancellationToken cancellationToken)
    {
        EmbeddingCalls[day] = EmbeddingCalls.GetValueOrDefault(day) + 1;
        return Task.CompletedTask;
    }

    private static string Key(byte[] authorRef) => Convert.ToHexString(authorRef);

    public Task<bool> TryReserveAuthorCallAsync(byte[] authorRef, DateTimeOffset now, int cap, CancellationToken cancellationToken)
    {
        var author = Key(authorRef);
        AuthorCalls.RemoveAll(call => call.Author == author && call.At <= now - TimeSpan.FromHours(24));
        if (AuthorCalls.Count(call => call.Author == author) >= cap)
        {
            return Task.FromResult(false);
        }

        AuthorCalls.Add((author, now));
        return Task.FromResult(true);
    }

    /// <summary>The author references whose calls were deleted by an account erasure, in order.</summary>
    public List<string> AuthorCallDeletes { get; } = [];

    public Task<int> DeleteAuthorCallsAsync(byte[] authorRef, CancellationToken cancellationToken)
    {
        AuthorCallDeletes.Add(Key(authorRef));
        return Task.FromResult(AuthorCalls.RemoveAll(call => call.Author == Key(authorRef)));
    }

    public Task ReleaseAuthorCallAsync(byte[] authorRef, DateTimeOffset reservedAt, CancellationToken cancellationToken)
    {
        var index = AuthorCalls.FindIndex(call => call.Author == Key(authorRef) && call.At == reservedAt);
        if (index >= 0)
        {
            AuthorCalls.RemoveAt(index);
        }

        return Task.CompletedTask;
    }

    public Task<DateTimeOffset?> GetOldestAuthorCallAsync(byte[] authorRef, DateTimeOffset since, CancellationToken cancellationToken) =>
        Task.FromResult(AuthorCalls.Where(call => call.Author == Key(authorRef) && call.At > since).Select(call => (DateTimeOffset?)call.At).Min());

    public Task AddExtraCallsAsync(DateOnly day, byte[] authorRef, DateTimeOffset now, int extra, CancellationToken cancellationToken)
    {
        ClaudeCalls[day] = ClaudeCalls.GetValueOrDefault(day) + extra;
        for (var index = 0; index < extra; index++)
        {
            AuthorCalls.Add((Key(authorRef), now));
        }

        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<Guid>> GetPurgeDueAsync(DateTimeOffset now, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<Guid>>([.. _listings.Values.Where(listing => listing.PurgeAfter <= now).Select(listing => listing.ListingId)]);

    public Task<IReadOnlyList<RescoreListing>> GetRescoreListingsAsync(Guid? after, int take, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<RescoreListing>>([.. _listings.Values
            .Where(listing => listing.Status == AiListingStatus.Active && (after is not { } cursor || listing.ListingId.CompareTo(cursor) > 0))
            .OrderBy(listing => listing.ListingId)
            .Take(take)
            .Select(listing => new RescoreListing(listing.ListingId, listing.Embedding?.ModelId))]);

    public Task<IReadOnlyList<Guid>> GetResumableAsync(DateTimeOffset now, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<Guid>>([.. _listings.Values
            .Where(listing => listing.Status == AiListingStatus.Active
                && ((!listing.AnalysisHeld && listing.Photos.Any(photo => photo.State == PhotoState.Pending || photo.IsDue(now)))
                    || (listing.ContextDueAt is { } contextDue && contextDue <= now)
                    || (IsUnfinished(listing.ListingId, listing.SourceVersion) && !(_leases.TryGetValue(listing.ListingId, out var lease) && lease.Until >= now))))
            .OrderBy(listing => listing.Photos.Select(photo => photo.DeferredUntil ?? listing.StatusSince).DefaultIfEmpty(listing.StatusSince).Min())
            .Select(listing => listing.ListingId)]);

    public Task<DateTimeOffset?> GetNextDueAsync(CancellationToken cancellationToken) =>
        Task.FromResult(_listings.Values.Where(listing => !listing.AnalysisHeld).SelectMany(listing => listing.Photos).Select(photo => photo.DeferredUntil)
            .Concat(_listings.Values.Where(listing => listing.Status == AiListingStatus.Active).Select(listing => listing.ContextDueAt))
            .Where(value => value is not null).Min());
}
