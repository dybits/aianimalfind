namespace Main.Application.Photos;

/// <summary>
/// Turns an uploaded file into the two stored renditions (ADR-0013): the bytes are sniffed, bounded, decoded, oriented and re-encoded
/// as new JPEGs, so no original byte and no metadata (EXIF, GPS, camera model, XMP, ICC text) is ever stored or served. The
/// implementation lives in the infrastructure so that the image library can be swapped without touching a use case.
/// </summary>
public interface IImageProcessor
{
    /// <summary>
    /// Processes one file. Never throws for a bad file: the result is <see cref="RejectedImage"/> with a stable code
    /// (<see cref="PhotoErrorCodes"/>). The caller has already checked the announced size; the implementation checks it again.
    /// </summary>
    Task<ImageProcessingResult> ProcessAsync(Stream original, CancellationToken cancellationToken);

    /// <summary>
    /// Looks at the file without decoding a pixel: size, magic bytes, the decoder's own format and the header limits. Returns the rejection
    /// <see langword="null"/> when the file may go on to <see cref="ProcessAsync"/>. A request checks all its files first, so a bad
    /// last file costs no decoding of the earlier ones.
    /// </summary>
    Task<RejectedImage?> CheckAsync(Stream original, CancellationToken cancellationToken);
}

/// <summary>
/// The decoder could not get a slot in time: too many images are being processed at the moment. The caller answers 503 with a wait and
/// nothing is rejected about the file itself.
/// </summary>
public sealed class ImageProcessingBusyException : Exception
{
    public ImageProcessingBusyException()
        : base("Image processing is busy.")
    {
    }
}

/// <summary>The outcome of <see cref="IImageProcessor.ProcessAsync"/>.</summary>
public abstract record ImageProcessingResult;

/// <summary>The file was accepted and re-encoded.</summary>
/// <param name="Full">The full-size JPEG (at most 2048 px on the long side).</param>
/// <param name="Thumb">The thumbnail JPEG (at most 480 px on the long side).</param>
/// <param name="Width">The pixel width of the full-size image (after orientation).</param>
/// <param name="Height">The pixel height of the full-size image (after orientation).</param>
public sealed record ProcessedImage(byte[] Full, byte[] Thumb, int Width, int Height) : ImageProcessingResult;

/// <summary>The file was rejected.</summary>
/// <param name="Code">One of <see cref="PhotoErrorCodes"/>.</param>
public sealed record RejectedImage(string Code) : ImageProcessingResult;

/// <summary>The stable codes of photo validation errors (design section 3.3). The Web client maps each to the story's English text.</summary>
public static class PhotoErrorCodes
{
    /// <summary>More than 5 MB (BR-7).</summary>
    public const string TooLarge = "photo.too-large";

    /// <summary>A GIF, or any known format other than JPEG, PNG and WebP.</summary>
    public const string UnsupportedType = "photo.unsupported-type";

    /// <summary>Not an image at all, truncated, or larger than the decoder allows.</summary>
    public const string InvalidImage = "photo.invalid-image";
}
