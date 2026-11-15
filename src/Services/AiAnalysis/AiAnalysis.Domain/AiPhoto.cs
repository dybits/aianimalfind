namespace AiAnalysis.Domain;

/// <summary>One photo of a listing and where it is in the chain (<c>ai.Photos</c>).</summary>
public sealed class AiPhoto
{
    /// <summary>After this many failed days a photo stays <see cref="PhotoState.Failed"/> until the photo set changes.</summary>
    public const int MaxFailDays = 2;

    // For EF Core.
    private AiPhoto()
    {
    }

    internal AiPhoto(Guid photoId, Guid listingId, int position)
    {
        PhotoId = photoId;
        ListingId = listingId;
        Position = position;
    }

    public Guid PhotoId { get; private set; }

    public Guid ListingId { get; private set; }

    /// <summary>The zero-based gallery position.</summary>
    public int Position { get; private set; }

    public PhotoState State { get; private set; }

    /// <summary>For a Deferred or Failed photo: when the next attempt may be made.</summary>
    public DateTimeOffset? DeferredUntil { get; private set; }

    public int FailCount { get; private set; }

    public DateTimeOffset? LastAttemptAt { get; private set; }

    internal void MoveTo(int position) => Position = position;

    /// <summary>True when the photo waits for an attempt that is due at <paramref name="now"/>.</summary>
    public bool IsDue(DateTimeOffset now) =>
        State is PhotoState.Deferred or PhotoState.Failed && DeferredUntil is { } until && until <= now;

    /// <summary>Back to Pending: a due retry, or the chain starts again.</summary>
    public void ResetToPending()
    {
        State = PhotoState.Pending;
        DeferredUntil = null;
    }

    /// <summary>The photo set changed: a Failed or Deferred photo gets a fresh start (the failure count too).</summary>
    public void ResetFailures()
    {
        if (State is PhotoState.Failed or PhotoState.Deferred)
        {
            State = PhotoState.Pending;
        }

        DeferredUntil = null;
        FailCount = 0;
    }

    /// <summary>A final step exists.</summary>
    public void MarkAnalysed(DateTimeOffset now)
    {
        State = PhotoState.Analysed;
        DeferredUntil = null;
        FailCount = 0;
        LastAttemptAt = now;
    }

    /// <summary>The photo shows a different animal than the earlier ones; it does not take part in the merge.</summary>
    public void MarkDifferentAnimal(DateTimeOffset now)
    {
        State = PhotoState.DifferentAnimal;
        DeferredUntil = null;
        FailCount = 0;
        LastAttemptAt = now;
    }

    /// <summary>A cap stops the photo until <paramref name="until"/>.</summary>
    public void Defer(DateTimeOffset until)
    {
        State = PhotoState.Deferred;
        DeferredUntil = until;
    }

    /// <summary>
    /// The provider failed after the retries: Failed with one more attempt at <paramref name="retryAt"/>, and none after the second failed
    /// day. <paramref name="permanent"/> (a request the provider rejected) allows no further attempt.
    /// </summary>
    public void Fail(DateTimeOffset now, DateTimeOffset retryAt, bool permanent)
    {
        State = PhotoState.Failed;
        LastAttemptAt = now;
        FailCount = permanent ? MaxFailDays : FailCount + 1;
        DeferredUntil = FailCount < MaxFailDays ? retryAt : null;
    }
}
