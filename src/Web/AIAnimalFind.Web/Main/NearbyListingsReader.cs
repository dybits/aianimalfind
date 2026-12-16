namespace AIAnimalFind.Web.Main;

/// <summary>
/// The "other animals near here" listings under a listing page (FEAT-035, D3): up to <see cref="NearbyListingsReader.Count"/> Active listings of the same species near the
/// PUBLIC point of the viewed listing, newest first, never the listing itself. The same list rules for every viewer: only the public card fields.
/// </summary>
internal interface INearbyListings
{
    /// <summary>
    /// The listings, or an empty list when there are none, when Main cannot be reached, when the time limit passes or when it answers 429 or "waking up". Never throws
    /// (except that an abort of the request itself simply ends the call).
    /// </summary>
    Task<IReadOnlyList<ListingSummaryWire>> GetAsync(string? species, ApproximateLocationWire location, Guid excludeListingId, CancellationToken cancellationToken);
}

/// <summary>
/// Asks Main through the existing anonymous search (species + the public point + 10 km, newest, 5 asked, own id removed, 4 shown). No cache: the keys are per cell and
/// species, so a shared entry would rarely be hit (backlog item 46 covers caching of listing reads). The call has its own limit of 1.5 seconds, handed to the client as the
/// CALLER's token, so a timeout here is never counted as a slow Main (that would mark the cold-start gate "suspect" and show the waking notice on the next page).
/// </summary>
internal sealed partial class NearbyListingsReader(IMainApiClient main, ILogger<NearbyListingsReader> logger) : INearbyListings
{
    /// <summary>How many listings the block shows.</summary>
    public const int Count = 4;

    /// <summary>The radius around the public point, in kilometres.</summary>
    public const double RadiusKm = 10;

    /// <summary>How long the page waits for the block.</summary>
    public static readonly TimeSpan DefaultLimit = TimeSpan.FromMilliseconds(1500);

    /// <summary>The time limit of one call (a property so a test can make it short).</summary>
    internal TimeSpan Limit { get; init; } = DefaultLimit;

    public async Task<IReadOnlyList<ListingSummaryWire>> GetAsync(string? species, ApproximateLocationWire location, Guid excludeListingId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(location);
        if (species is null || !SearchListingsRequest.SpeciesNames.Contains(species))
        {
            return [];
        }

        // Five are asked because only the listing itself is removed afterwards.
        var request = new SearchListingsRequest(Species: species, Latitude: location.Latitude, Longitude: location.Longitude, RadiusKm: RadiusKm, Sort: "newest", Page: 1, PageSize: Count + 1);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(Limit);

        try
        {
            var result = await main.SearchNearbyAsync(request, limit.Token);
            if (!result.IsSuccess)
            {
                return [];
            }

            return [.. (result.Value.Items ?? []).Where(item => item.Id != excludeListingId).Take(Count).Select(RecentListings.PublicCard)];
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // The visitor left: nothing to show, nothing to log.
            throw;
        }
        catch (OperationCanceledException)
        {
            // Our own limit. No listing id and no coordinates in the line.
            LogLimitPassed(logger, (int)Limit.TotalMilliseconds);
            return [];
        }
        catch (Exception exception)
        {
            // Only the type of the failure: a message could carry the address of the request, which holds the coordinates.
            var failure = exception.GetType().Name;
            LogFailed(logger, failure);
            return [];
        }
    }

    [LoggerMessage(EventId = 3501, Level = LogLevel.Information, Message = "Nearby listings: the {LimitMs} ms limit passed, the block is left out.")]
    private static partial void LogLimitPassed(ILogger logger, int limitMs);

    [LoggerMessage(EventId = 3502, Level = LogLevel.Information, Message = "Nearby listings: the call failed ({ExceptionType}), the block is left out.")]
    private static partial void LogFailed(ILogger logger, string exceptionType);
}
