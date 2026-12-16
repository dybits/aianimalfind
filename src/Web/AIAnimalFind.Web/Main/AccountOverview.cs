namespace AIAnimalFind.Web.Main;

/// <summary>A number on the account page. When <see cref="IsComplete"/> is false the page only knows "at least this many" and writes it with a plus sign.</summary>
/// <param name="Count">The number counted in the page of items Web holds.</param>
/// <param name="IsComplete">Whether the page proves that nothing more exists behind it.</param>
internal sealed record AccountCount(int Count, bool IsComplete);

/// <summary>The new chip matches of the person's active listings (FEAT-017, AI suggestions are not counted).</summary>
/// <param name="Sum">The sum of <c>NewMatchCount</c> of the active items; only a lower bound when <see cref="IsComplete"/> is false.</param>
/// <param name="IsComplete">Whether every active listing is on the page.</param>
/// <param name="FirstTitle">The title of the first active listing with a new match, or <see langword="null"/>.</param>
/// <param name="ListingsWithMatches">How many active listings have a new match.</param>
/// <param name="SingleListingId">The id of that listing when it is exactly one, else <see langword="null"/>.</param>
internal sealed record AccountMatches(int Sum, bool IsComplete, string? FirstTitle, int ListingsWithMatches, Guid? SingleListingId);

/// <summary>The received requests that still wait for an answer.</summary>
/// <param name="Count">Open requests whose deadline has not passed.</param>
/// <param name="IsComplete">Whether the page proves that no more open request exists behind it.</param>
/// <param name="EarliestDeadline">The nearest deadline; only set when the count is complete and not zero.</param>
internal sealed record AccountRequests(int Count, bool IsComplete, DateTimeOffset? EarliestDeadline);

/// <summary>What <see cref="AccountOverview.Build"/> tells the account page. A part that failed is <see langword="null"/>.</summary>
/// <param name="OnBoard">The active listings; <see langword="null"/> when the listing call failed.</param>
/// <param name="Matches">The new chip matches; <see langword="null"/> when the listing call failed.</param>
/// <param name="Requests">The open requests; <see langword="null"/> when the request call failed.</param>
/// <param name="Own">The first three active listings, newest first.</param>
/// <param name="HasAny">The person has at least one listing of any status (known only after a successful listing call).</param>
/// <param name="NoListings">The listing call succeeded and the person has no listing at all.</param>
/// <param name="NoActive">The person has listings, but none is active.</param>
internal sealed record AccountOverviewResult(
    AccountCount? OnBoard,
    AccountMatches? Matches,
    AccountRequests? Requests,
    IReadOnlyList<MyListingWire> Own,
    bool HasAny,
    bool NoListings,
    bool NoActive);

/// <summary>
/// The numbers of the account page (FEAT-038), counted from the two lists Web already reads. Pure: no call and no clock (the time is a parameter).
/// <c>Total</c> counts ended items too, so it is never shown as a number; a count is complete only when the page itself proves it (a not active
/// item sits on the page, because Main sorts the active ones first, or the page holds everything).
/// </summary>
internal static class AccountOverview
{
    /// <summary>How many of the person's own listings the first sheet lists.</summary>
    public const int OwnRows = 3;

    private const string Active = "Active";
    private const string Open = "Open";

    public static AccountOverviewResult Build(MyListingsWire? listings, ContactRequestPageWire? requests, DateTimeOffset now) =>
        new(
            OnBoard: ListingCount(listings),
            Matches: MatchesOf(listings),
            Requests: RequestsOf(requests, now),
            Own: OwnOf(listings),
            HasAny: listings is { Total: > 0 } || (listings?.Items?.Count ?? 0) > 0,
            NoListings: listings is not null && listings.Total <= 0 && (listings.Items?.Count ?? 0) == 0,
            NoActive: listings is not null && (listings.Items?.Count ?? 0) > 0 && !listings.Items!.Any(IsActive));

    private static bool IsActive(MyListingWire item) => item.Status == Active;

    private static bool ListingsComplete(MyListingsWire listings)
    {
        var items = listings.Items ?? [];
        return items.Any(item => !IsActive(item)) || listings.Total <= items.Count;
    }

    private static AccountCount? ListingCount(MyListingsWire? listings) =>
        listings is null ? null : new((listings.Items ?? []).Count(IsActive), ListingsComplete(listings));

    private static AccountMatches? MatchesOf(MyListingsWire? listings)
    {
        if (listings is null)
        {
            return null;
        }

        var withMatches = (listings.Items ?? []).Where(item => IsActive(item) && item.NewMatchCount > 0).ToList();
        return new(
            withMatches.Sum(item => item.NewMatchCount),
            ListingsComplete(listings),
            withMatches.Count > 0 ? withMatches[0].Title : null,
            withMatches.Count,
            withMatches.Count == 1 ? withMatches[0].Id : null);
    }

    private static AccountRequests? RequestsOf(ContactRequestPageWire? requests, DateTimeOffset now)
    {
        if (requests is null)
        {
            return null;
        }

        var items = requests.Items ?? [];

        // An Open request past its deadline is ended in effect, though Main may not have closed it yet.
        var open = items.Where(item => item.Status == Open && (item.ExpiresAt is null || item.ExpiresAt > now)).ToList();
        var complete = open.Count < items.Count || requests.Total <= items.Count;
        DateTimeOffset? earliest = complete && open.Count > 0 ? open.Where(item => item.ExpiresAt is not null).Min(item => item.ExpiresAt) : null;
        return new(open.Count, complete, earliest);
    }

    private static IReadOnlyList<MyListingWire> OwnOf(MyListingsWire? listings) =>
        listings is null ? [] : [.. (listings.Items ?? []).Where(IsActive).OrderByDescending(item => item.CreatedAt).Take(OwnRows)];
}
