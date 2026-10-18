namespace AiAnalysis.Domain;

/// <summary>
/// The work bookkeeping of one listing (<c>ai.ListingWork</c>): the newest requested version, the processed one, the lease that keeps two
/// invocations from running the chain of one listing at once, and the cycle counter of the day.
/// </summary>
public sealed class ListingWork
{
    // For EF Core.
    private ListingWork()
    {
    }

    public ListingWork(Guid listingId)
    {
        ListingId = listingId;
    }

    public Guid ListingId { get; private set; }

    /// <summary>The newest state version a trigger asked for.</summary>
    public long RequestedVersion { get; private set; }

    /// <summary>The version the last finished chain run was based on.</summary>
    public long ProcessedVersion { get; private set; }

    public Guid? LeaseOwner { get; private set; }

    public DateTimeOffset? LeaseUntil { get; private set; }

    /// <summary>The UTC day <see cref="CyclesToday"/> counts for.</summary>
    public DateOnly? CyclesDay { get; private set; }

    public byte CyclesToday { get; private set; }

    /// <summary>Records that a trigger asked for this version (never goes back).</summary>
    public void Request(long version) => RequestedVersion = Math.Max(RequestedVersion, version);

    /// <summary>
    /// Counts one analysis cycle for <paramref name="today"/>. Returns <see langword="false"/> (and counts nothing) when the listing has
    /// already used <paramref name="maxPerDay"/> cycles today.
    /// </summary>
    public bool TryBeginCycle(DateOnly today, int maxPerDay)
    {
        if (CyclesDay != today)
        {
            CyclesDay = today;
            CyclesToday = 0;
        }

        if (CyclesToday >= maxPerDay)
        {
            return false;
        }

        CyclesToday++;
        return true;
    }
}
