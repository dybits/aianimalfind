using Microsoft.Extensions.Options;

namespace AIAnimalFind.Web.Main;

/// <summary>
/// The four newest public listings for the "Recently posted" strip on Home (FEAT-014, slice 7). The same list for every visitor: it holds only the
/// public card fields and is never built from a signed-in person's data. An empty list means "show nothing".
/// </summary>
internal interface IRecentListings
{
    /// <summary>The newest listings (at most <see cref="RecentListings.Count"/>), or an empty list when there are none or Main cannot be reached. Never throws.</summary>
    Task<IReadOnlyList<ListingSummaryWire>> GetAsync(CancellationToken cancellationToken);
}

/// <summary>
/// One shared entry in memory per instance (the architecture of FEAT-014, section 2): a good answer lives for 60 seconds, a failed one for 10 so an
/// outage is not asked again on every Home view and does not hide listings long after it ends. A cold or expired entry is refilled by one call to Main
/// whatever the number of visitors (single flight); the others wait for that answer, but never longer than the wait limit. A moderated or closed listing can
/// stay up to one lifetime; its link then gives the normal "no longer available" page and its photo is refused by the proxy at once.
/// </summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1001", Justification = "Singleton for the whole process; the semaphore has no wait handle, and disposing it could race an in-flight Release.")]
internal sealed class RecentListingsCache(TimeProvider time)
{
    /// <summary>How long a good answer is used.</summary>
    internal static readonly TimeSpan SuccessLifetime = TimeSpan.FromSeconds(60);

    /// <summary>How long a failure (stored as an empty list) is used.</summary>
    internal static readonly TimeSpan FailureLifetime = TimeSpan.FromSeconds(10);

    private static readonly IReadOnlyList<ListingSummaryWire> _none = [];

    /// <summary>
    /// Returned by a load that ended in "the backend is waking up" (FEAT-019): the caller gets an empty list and nothing is stored, so the page that
    /// reloads when the backend is ready does not meet a stored failure.
    /// </summary>
    internal static readonly IReadOnlyList<ListingSummaryWire> DoNotStore = new List<ListingSummaryWire>().AsReadOnly();

    // Not disposed on purpose: a singleton for the whole process, the semaphore never creates a wait handle, and a Dispose could race an in-flight Release.
    private readonly SemaphoreSlim _refill = new(1, 1);
    private Entry? _entry;

    private sealed record Entry(IReadOnlyList<ListingSummaryWire> Items, DateTimeOffset Until);

    /// <summary>
    /// The stored list while it is fresh, otherwise the result of <paramref name="load"/> (a <see langword="null"/> result or an exception is a failure).
    /// A caller that gives up (its request was aborted, or the wait limit passed) gets an empty list and stores nothing.
    /// </summary>
    public async Task<IReadOnlyList<ListingSummaryWire>> GetAsync(
        Func<CancellationToken, Task<IReadOnlyList<ListingSummaryWire>?>> load,
        TimeSpan waitLimit,
        CancellationToken cancellationToken)
    {
        if (TryFresh(out var fresh))
        {
            return fresh;
        }

        try
        {
            if (!await _refill.WaitAsync(waitLimit, cancellationToken))
            {
                return _none;
            }
        }
        catch (OperationCanceledException)
        {
            return _none;
        }

        try
        {
            // Another visitor may have refilled the entry while this one waited: take its value.
            if (TryFresh(out fresh))
            {
                return fresh;
            }

            IReadOnlyList<ListingSummaryWire>? loaded;
            try
            {
                loaded = await load(cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                // This visitor left. It says nothing about Main, so nothing is stored and the next visitor asks.
                return _none;
            }
            catch (Exception)
            {
                loaded = null;
            }

            if (ReferenceEquals(loaded, DoNotStore))
            {
                return _none;
            }

            var items = loaded ?? _none;
            Volatile.Write(ref _entry, new Entry(items, time.GetUtcNow() + (loaded is null ? FailureLifetime : SuccessLifetime)));
            return items;
        }
        finally
        {
            _refill.Release();
        }
    }

    /// <summary>Drops the stored answer (good or failed): the next caller asks Main. Used when a cold start ends.</summary>
    public void Clear() => Volatile.Write(ref _entry, null);

    private bool TryFresh(out IReadOnlyList<ListingSummaryWire> items)
    {
        var entry = Volatile.Read(ref _entry);
        if (entry is not null && entry.Until > time.GetUtcNow())
        {
            items = entry.Items;
            return true;
        }

        items = _none;
        return false;
    }
}

/// <summary>
/// Asks Main for the newest listings without the viewer's token (an anonymous call) and keeps the answer in <see cref="RecentListingsCache"/>. Only the
/// public card fields are kept: no distance, no creation time, nothing of the person who triggered the refill.
/// </summary>
internal sealed class RecentListings(IMainApiClient main, RecentListingsCache cache, IOptions<MainApiOptions> options) : IRecentListings
{
    /// <summary>How many listings the strip shows.</summary>
    public const int Count = 4;

    public Task<IReadOnlyList<ListingSummaryWire>> GetAsync(CancellationToken cancellationToken) =>
        cache.GetAsync(LoadAsync, options.Value.Timeout, cancellationToken);

    private async Task<IReadOnlyList<ListingSummaryWire>?> LoadAsync(CancellationToken cancellationToken)
    {
        var result = await main.SearchListingsAnonymousAsync(new SearchListingsRequest(Sort: "newest", Page: 1, PageSize: Count), cancellationToken);
        if (!result.IsSuccess)
        {
            return result.Failure.Reason == MainUnavailableReason.Waking ? RecentListingsCache.DoNotStore : null;
        }

        return [.. (result.Value.Items ?? []).Take(Count).Select(PublicCard)];
    }

    /// <summary>The public card fields only. A copy, so nothing else of the wire object is kept or shared.</summary>
    internal static ListingSummaryWire PublicCard(ListingSummaryWire item) => new()
    {
        Id = item.Id,
        Title = item.Title,
        Type = item.Type,
        Species = item.Species,
        AreaText = item.AreaText,
        OccurredOn = item.OccurredOn,
        SightingOnly = item.SightingOnly,
        ThumbnailPhotoId = item.ThumbnailPhotoId,
    };
}
