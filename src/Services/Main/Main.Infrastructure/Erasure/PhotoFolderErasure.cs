namespace Main.Infrastructure.Erasure;

/// <summary>
/// A photo folder (<c>listings/{listingId:N}/</c>) that still has to be deleted from Blob Storage after an account erasure
/// (<c>main.PhotoFolderErasures</c>, FEAT-010). Written in the erasure transaction, removed once the folder is gone; the retrier repeats
/// the delete with backoff until then. It holds ids and times only: the listing row itself is already hard-deleted, so there is no
/// foreign key.
/// </summary>
public sealed class PhotoFolderErasure
{
    // For EF Core.
    private PhotoFolderErasure()
    {
    }

    public PhotoFolderErasure(Guid listingId, DateTimeOffset requestedAt)
    {
        ListingId = listingId;
        RequestedAt = requestedAt;
        NextAttemptAt = requestedAt;
    }

    /// <summary>The former listing id (also the folder name); the table key.</summary>
    public Guid ListingId { get; private set; }

    public DateTimeOffset RequestedAt { get; private set; }

    /// <summary>How many times the retrier failed to delete the folder (the inline attempt right after the commit is not counted).</summary>
    public int Attempts { get; private set; }

    /// <summary>When the retrier tries next.</summary>
    public DateTimeOffset NextAttemptAt { get; private set; }

    /// <summary>Records a failed attempt and when to try again.</summary>
    public void RecordFailure(DateTimeOffset nextAttemptAt)
    {
        Attempts++;
        NextAttemptAt = nextAttemptAt;
    }
}
