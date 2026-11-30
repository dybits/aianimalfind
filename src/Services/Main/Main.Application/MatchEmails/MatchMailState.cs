namespace Main.Application.MatchEmails;

/// <summary>
/// What the match-mail planner remembers between passes (one instance for the process). It lets a poll that finds nothing new end without opening
/// the database (ADR-0037): the watermark of the result documents, the documents already read at their last-modified time, and when the queue pass
/// has something to do on its own (a limit that lifts).
/// </summary>
public sealed class MatchMailState
{
    private readonly Dictionary<Guid, DateTimeOffset> _seen = [];

    /// <summary>True once the cursor was read from the database.</summary>
    public bool Initialised { get; set; }

    /// <summary>True once the go-live baseline exists.</summary>
    public bool Baselined { get; set; }

    /// <summary>The newest result document processed (the cursor in the database mirrors it).</summary>
    public DateTimeOffset Watermark { get; set; }

    /// <summary>True when the next pass must run the chip sweep (at start-up, after a failure).</summary>
    public bool ChipSweepDue { get; set; } = true;

    /// <summary>True when the next pass must run the queue pass whatever else happened (start-up, new notices).</summary>
    public bool QueueDue { get; set; } = true;

    /// <summary>When a limit lifts and pending notices can move (UTC midnight, the end of the hourly window), or <see langword="null"/>.</summary>
    public DateTimeOffset? QueueWake { get; set; }

    /// <summary>True when the document was already processed at this last-modified time.</summary>
    public bool WasSeen(Guid listingId, DateTimeOffset lastModified) =>
        _seen.TryGetValue(listingId, out var seen) && seen >= lastModified;

    /// <summary>Remembers that the document was processed at this time.</summary>
    public void MarkSeen(Guid listingId, DateTimeOffset lastModified) => _seen[listingId] = lastModified;

    /// <summary>Forgets documents older than <paramref name="before"/> (they are outside the listing window anyway).</summary>
    public void Prune(DateTimeOffset before)
    {
        foreach (var stale in _seen.Where(pair => pair.Value < before).Select(pair => pair.Key).ToList())
        {
            _seen.Remove(stale);
        }
    }
}
