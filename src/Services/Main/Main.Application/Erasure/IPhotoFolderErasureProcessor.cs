namespace Main.Application.Erasure;

/// <summary>Deletes one photo folder and its pending row (FEAT-010). Shared by the erase handler (right after the commit) and the retrier.</summary>
public interface IPhotoFolderErasureProcessor
{
    /// <summary>
    /// Deletes <c>listings/{id}/</c> from Blob and then the pending row. Returns <see langword="true"/> when both are done (an empty
    /// folder counts as done); on a failure it logs the exception type, keeps the row and returns <see langword="false"/>. It never throws
    /// except for cancellation.
    /// </summary>
    Task<bool> TryEraseAsync(Guid listingId, CancellationToken cancellationToken);
}

/// <summary>Wakes the photo-folder retrier when new work is pending (the retrier sleeps while nothing is pending, so a paused database is not woken).</summary>
public interface IPhotoFolderErasureSignal
{
    /// <summary>Tells the retrier there is pending work. Never blocks.</summary>
    void Notify();
}
