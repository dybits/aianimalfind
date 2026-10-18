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

    public void AddStep(PhotoStep photoStep) => Steps.Add(photoStep);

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

    public Task<IReadOnlyList<DateTimeOffset>> GetStepTimesAsync(byte[] authorRef, DateTimeOffset since, CancellationToken cancellationToken)
    {
        var owned = _listings.Values.Where(listing => listing.AuthorRef.AsSpan().SequenceEqual(authorRef)).SelectMany(listing => listing.Photos).Select(photo => photo.PhotoId).ToHashSet();
        return Task.FromResult<IReadOnlyList<DateTimeOffset>>([.. Steps.Where(step => owned.Contains(step.PhotoId) && step.CreatedAt > since).Select(step => step.CreatedAt).Order()]);
    }

    public Task<IReadOnlyList<Guid>> GetPurgeDueAsync(DateTimeOffset now, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<Guid>>([.. _listings.Values.Where(listing => listing.PurgeAfter <= now).Select(listing => listing.ListingId)]);

    public Task<IReadOnlyList<Guid>> GetResumableAsync(DateTimeOffset now, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<Guid>>([.. _listings.Values
            .Where(listing => listing.Status == AiListingStatus.Active && listing.Photos.Any(photo => photo.State == PhotoState.Pending || photo.IsDue(now)))
            .OrderBy(listing => listing.Photos.Min(photo => photo.DeferredUntil ?? listing.StatusSince))
            .Select(listing => listing.ListingId)]);

    public Task<DateTimeOffset?> GetNextDueAsync(CancellationToken cancellationToken) =>
        Task.FromResult(_listings.Values.SelectMany(listing => listing.Photos).Select(photo => photo.DeferredUntil).Where(value => value is not null).Min());
}
