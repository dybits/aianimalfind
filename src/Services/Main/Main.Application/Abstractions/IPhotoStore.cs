namespace Main.Application.Abstractions;

/// <summary>Which stored rendition of a photo.</summary>
public enum PhotoSize
{
    /// <summary>At most 480 px on the long side.</summary>
    Thumb,

    /// <summary>At most 2048 px on the long side.</summary>
    Full,
}

/// <summary>
/// The private photo container (ADR-0013). Blob names are derived from server-generated ids only. Implementations map every
/// failure of the storage service to <see cref="PhotoStoreUnavailableException"/>, so callers never see SDK types or messages.
/// </summary>
public interface IPhotoStore
{
    /// <summary>Stores one rendition as <c>image/jpeg</c>. Never overwrites: a name that exists is a <see cref="PhotoStoreConflictException"/>.</summary>
    Task UploadAsync(Guid listingId, Guid photoId, PhotoSize size, ReadOnlyMemory<byte> content, CancellationToken cancellationToken);

    /// <summary>Opens a rendition for streaming, or returns <see langword="null"/> when it does not exist.</summary>
    Task<StoredPhoto?> OpenReadAsync(Guid listingId, Guid photoId, PhotoSize size, CancellationToken cancellationToken);

    /// <summary>Deletes both renditions of a photo; absent blobs are not an error.</summary>
    Task DeleteAsync(Guid listingId, Guid photoId, CancellationToken cancellationToken);

    /// <summary>
    /// Deletes every blob under the listing's folder, whatever its name (it also catches orphans of earlier failed cleanups). An empty or
    /// missing folder is success, so the call is idempotent (account erasure, FEAT-010).
    /// </summary>
    Task DeleteListingFolderAsync(Guid listingId, CancellationToken cancellationToken);
}

/// <summary>An open stored photo. Dispose it when the response has been written.</summary>
/// <param name="Content">The JPEG bytes.</param>
/// <param name="Length">The length in bytes.</param>
public sealed record StoredPhoto(Stream Content, long Length) : IAsyncDisposable
{
    public ValueTask DisposeAsync() => Content.DisposeAsync();
}

/// <summary>The photo store cannot be used (no connection, no permission, throttled, timeout). Carries no SDK message.</summary>
public sealed class PhotoStoreUnavailableException : Exception
{
    public PhotoStoreUnavailableException()
        : base("The photo store is unavailable.")
    {
    }

    public PhotoStoreUnavailableException(string message)
        : base(message)
    {
    }

    public PhotoStoreUnavailableException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>An upload found its target name already taken (the ids are server-generated, so this is a bug or a replay).</summary>
public sealed class PhotoStoreConflictException : Exception
{
    public PhotoStoreConflictException()
        : base("The photo already exists in the store.")
    {
    }

    public PhotoStoreConflictException(string message)
        : base(message)
    {
    }

    public PhotoStoreConflictException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
