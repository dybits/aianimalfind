namespace Main.Application.Erasure;

/// <summary>A photo folder that still has to be deleted from Blob.</summary>
/// <param name="ListingId">The former listing id (the folder name).</param>
/// <param name="Attempts">How many times the retrier already failed.</param>
/// <param name="RequestedAt">When the erasure was requested.</param>
public sealed record PendingPhotoFolder(Guid ListingId, int Attempts, DateTimeOffset RequestedAt);

/// <summary>How much photo-folder work is waiting (for the log line and the gauge).</summary>
/// <param name="Count">The number of pending folders.</param>
/// <param name="Oldest">When the oldest request was made, or <see langword="null"/> when nothing is pending.</param>
public sealed record PendingPhotoFolderSummary(int Count, DateTimeOffset? Oldest);

/// <summary>The pending photo-folder rows (<c>main.PhotoFolderErasures</c>), each write in its own short statement (no unit of work).</summary>
public interface IPhotoFolderErasureStore
{
    /// <summary>Removes the row once the folder is gone. A missing row is not an error.</summary>
    Task RemoveAsync(Guid listingId, CancellationToken cancellationToken);

    /// <summary>The rows whose next attempt is due, oldest request first, at most <paramref name="max"/>.</summary>
    Task<IReadOnlyList<PendingPhotoFolder>> GetDueAsync(DateTimeOffset now, int max, CancellationToken cancellationToken);

    /// <summary>Counts one more failure and sets when to try again.</summary>
    Task RecordFailureAsync(Guid listingId, DateTimeOffset nextAttemptAt, CancellationToken cancellationToken);

    /// <summary>The earliest next attempt of any pending row, or <see langword="null"/> when nothing is pending.</summary>
    Task<DateTimeOffset?> GetEarliestNextAttemptAsync(CancellationToken cancellationToken);

    /// <summary>The number of pending rows and the oldest request.</summary>
    Task<PendingPhotoFolderSummary> GetSummaryAsync(CancellationToken cancellationToken);
}
