using Main.Application.Abstractions;
using Main.Application.Observability;
using Microsoft.Extensions.Logging;

namespace Main.Application.Erasure;

/// <summary>
/// Deletes the Blob folder of an erased listing, then the pending row. The row is removed only after the folder delete succeeded, so a
/// crash in between repeats an idempotent delete and never loses work.
/// </summary>
public sealed class PhotoFolderErasureProcessor(
    IPhotoStore photos,
    IPhotoFolderErasureStore pending,
    ILogger<PhotoFolderErasureProcessor> logger) : IPhotoFolderErasureProcessor
{
    public async Task<bool> TryEraseAsync(Guid listingId, CancellationToken cancellationToken)
    {
        try
        {
            await photos.DeleteListingFolderAsync(listingId, cancellationToken);
            await pending.RemoveAsync(listingId, cancellationToken);
            return true;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            MainLog.PhotoFolderErasureFailed(logger, listingId, exception.GetType().Name);
            return false;
        }
    }
}
