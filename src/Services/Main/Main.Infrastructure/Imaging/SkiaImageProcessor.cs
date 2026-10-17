using Main.Application.Listings;
using Main.Application.Photos;
using Microsoft.Extensions.Options;
using SkiaSharp;

namespace Main.Infrastructure.Imaging;

/// <summary>
/// The image pipeline of ADR-0013 on SkiaSharp (MIT): magic-byte sniffing, a header check before any pixel is decoded (a decompression
/// bomb is rejected from its header alone), a scaled decode close to the target size, EXIF orientation applied, transparency flattened
/// on white, and new JPEG encoder output for the full image (at most 2048 px, quality 85) and the thumbnail (at most 480 px,
/// quality 80). The encoder writes no EXIF, GPS, camera model, XMP, IPTC or colour profile, and the original bytes are never kept.
/// Decoding is done at most twice at a time in the whole process.
/// </summary>
internal sealed class SkiaImageProcessor(IOptions<ListingsOptions> options, ImageProcessingGate gate) : IImageProcessor
{
    /// <summary>The longest side of the stored full-size image.</summary>
    public const int FullMaxSide = 2048;

    /// <summary>The longest side of the stored thumbnail.</summary>
    public const int ThumbMaxSide = 480;

    public const int FullQuality = 85;
    public const int ThumbQuality = 80;

    /// <summary>No image with a side above this is decoded, whatever its format.</summary>
    public const int MaxSide = 10_000;

    /// <summary>The pixel limit of JPEG and WebP, which can be decoded at a reduced size.</summary>
    public const long MaxScalablePixels = 50_000_000;

    /// <summary>The pixel limit of PNG, which is always decoded in full.</summary>
    public const long MaxPngPixels = 16_000_000;

    /// <summary>
    /// The pixel limit of a progressive JPEG: the decoder holds the coefficients of the whole image whatever the output scale
    /// (about 6 bytes a pixel), so a lower limit than for a baseline file keeps two parallel decodes small (SEC-F5A-01 d).
    /// </summary>
    public const long MaxProgressivePixels = 24_000_000;

    public async Task<RejectedImage?> CheckAsync(Stream original, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(original);

        var bytes = await ReadBoundedAsync(original, options.Value.MaxPhotoBytes, cancellationToken);
        if (bytes is null)
        {
            return new RejectedImage(PhotoErrorCodes.TooLarge);
        }

        var kind = ImageSniffer.Sniff(bytes);
        return kind switch
        {
            ImageKind.Gif => new RejectedImage(PhotoErrorCodes.UnsupportedType),
            ImageKind.Unknown => new RejectedImage(PhotoErrorCodes.InvalidImage),
            _ => CheckHeader(bytes, kind),
        };
    }

    /// <summary>The checks that need the header only (no pixel is decoded): the decoder agrees with the sniffed kind and the limits hold.</summary>
    internal static RejectedImage? CheckHeader(byte[] bytes, ImageKind kind)
    {
        try
        {
            using var data = SKData.CreateCopy(bytes);
            using var codec = SKCodec.Create(data);
            return codec is not null && HeaderIsAcceptable(codec, bytes, kind) ? null : new RejectedImage(PhotoErrorCodes.InvalidImage);
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or OutOfMemoryException)
        {
            return new RejectedImage(PhotoErrorCodes.InvalidImage);
        }
    }

    private static bool HeaderIsAcceptable(SKCodec codec, byte[] bytes, ImageKind kind)
    {
        if (!FormatMatches(codec.EncodedFormat, kind) || !HeaderIsAcceptable(codec.Info, kind))
        {
            return false;
        }

        var pixels = (long)codec.Info.Width * codec.Info.Height;
        return kind != ImageKind.Jpeg || pixels <= MaxProgressivePixels || !IsProgressiveJpeg(bytes);
    }

    /// <summary>
    /// <see langword="false"/> only when the marker walk cleanly reaches a baseline, extended-sequential or lossless frame header (SOF0, SOF1,
    /// SOF3); a progressive frame header (SOF2, 6, 10, 14) says <see langword="true"/>. It fails closed: a stray byte between segments
    /// (libjpeg skips it), data that ends before a frame header, a scan or the end of the image before any frame, or a nonsense segment
    /// length all count as progressive, so the lower pixel limit applies (SEC-F5A-09). Only the segments before the first scan are read.
    /// </summary>
    internal static bool IsProgressiveJpeg(ReadOnlySpan<byte> bytes)
    {
        var position = 2;
        while (position + 4 <= bytes.Length)
        {
            if (bytes[position] != 0xFF)
            {
                return true;
            }

            var marker = bytes[position + 1];
            if (marker == 0xFF)
            {
                position++;
                continue;
            }

            switch (marker)
            {
                case 0xC0 or 0xC1 or 0xC3:
                    return false;
                case 0xC2 or 0xC6 or 0xCA or 0xCE or 0xDA or 0xD9:
                    return true;
                case 0x01 or (>= 0xD0 and <= 0xD8):
                    position += 2;
                    continue;
            }

            var length = (bytes[position + 2] << 8) | bytes[position + 3];
            if (length < 2)
            {
                return true;
            }

            position += 2 + length;
        }

        return true;
    }

    public async Task<ImageProcessingResult> ProcessAsync(Stream original, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(original);

        var bytes = await ReadBoundedAsync(original, options.Value.MaxPhotoBytes, cancellationToken);
        if (bytes is null)
        {
            return new RejectedImage(PhotoErrorCodes.TooLarge);
        }

        var kind = ImageSniffer.Sniff(bytes);
        switch (kind)
        {
            case ImageKind.Gif:
                return new RejectedImage(PhotoErrorCodes.UnsupportedType);
            case ImageKind.Unknown:
                return new RejectedImage(PhotoErrorCodes.InvalidImage);
        }

        using var lease = await gate.EnterAsync(cancellationToken);
        return await Task.Run(() => Process(bytes, kind), cancellationToken);
    }

    /// <summary>Reads the stream, giving up (<see langword="null"/>) as soon as it is longer than the limit.</summary>
    internal static async Task<byte[]?> ReadBoundedAsync(Stream stream, long limit, CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[81_920];
        int read;
        while ((read = await stream.ReadAsync(chunk, cancellationToken)) > 0)
        {
            if (buffer.Length + read > limit)
            {
                return null;
            }

            buffer.Write(chunk, 0, read);
        }

        return buffer.ToArray();
    }

    internal static ImageProcessingResult Process(byte[] bytes, ImageKind kind)
    {
        try
        {
            using var data = SKData.CreateCopy(bytes);
            using var codec = SKCodec.Create(data);
            if (codec is null || !HeaderIsAcceptable(codec, bytes, kind))
            {
                return new RejectedImage(PhotoErrorCodes.InvalidImage);
            }

            using var decoded = Decode(codec, kind);
            if (decoded is null)
            {
                return new RejectedImage(PhotoErrorCodes.InvalidImage);
            }

            // Scale first, then rotate: the rotated copy is at most 2048 px, not the size of the decoded image. Scaling keeps the alpha
            // channel, so transparency is still flattened on white by Orient.
            using var scaled = NeedsScaling(decoded, FullMaxSide) ? FitWithin(decoded, FullMaxSide) : null;
            using var full = Orient(scaled ?? decoded, codec.EncodedOrigin);
            using var thumb = FitWithin(full, ThumbMaxSide);

            return new ProcessedImage(EncodeJpeg(full, FullQuality), EncodeJpeg(thumb, ThumbQuality), full.Width, full.Height);
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or OutOfMemoryException)
        {
            // A file the library cannot handle is an invalid file, not a server error. Nothing of the exception is kept: it may quote the input.
            return new RejectedImage(PhotoErrorCodes.InvalidImage);
        }
    }

    /// <summary>The decoder's own idea of the format must agree with the sniffed one: the pixel limit is chosen by the sniffed kind.</summary>
    internal static bool FormatMatches(SKEncodedImageFormat format, ImageKind kind) => (kind, format) is
        (ImageKind.Jpeg, SKEncodedImageFormat.Jpeg) or (ImageKind.Png, SKEncodedImageFormat.Png) or (ImageKind.WebP, SKEncodedImageFormat.Webp);

    /// <summary>The checks that need the header only: the largest side, and the number of pixels the format allows.</summary>
    internal static bool HeaderIsAcceptable(SKImageInfo info, ImageKind kind)
    {
        if (info.Width <= 0 || info.Height <= 0 || info.Width > MaxSide || info.Height > MaxSide)
        {
            return false;
        }

        var pixels = (long)info.Width * info.Height;
        return kind == ImageKind.Png ? pixels <= MaxPngPixels : pixels <= MaxScalablePixels;
    }

    private static SKBitmap? Decode(SKCodec codec, ImageKind kind)
    {
        var width = codec.Info.Width;
        var height = codec.Info.Height;
        var longSide = Math.Max(width, height);

        // JPEG and WebP can be decoded at a reduced size straight away: a 40 MP photo never exists as 40 MP of pixels.
        if (kind is ImageKind.Jpeg or ImageKind.WebP && longSide > FullMaxSide)
        {
            var scaled = codec.GetScaledDimensions((float)FullMaxSide / longSide);
            if (scaled.Width > 0 && scaled.Height > 0)
            {
                (width, height) = (scaled.Width, scaled.Height);
            }
        }

        var info = new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul, SKColorSpace.CreateSrgb());
        var bitmap = new SKBitmap(info);

        // Anything but a complete decode (a truncated or damaged file) is rejected: a half image is not stored.
        if (codec.GetPixels(info, bitmap.GetPixels()) != SKCodecResult.Success)
        {
            bitmap.Dispose();
            return null;
        }

        return bitmap;
    }

    /// <summary>Applies the EXIF orientation and flattens any transparency on white. The result is opaque.</summary>
    internal static SKBitmap Orient(SKBitmap source, SKEncodedOrigin origin)
    {
        var swap = origin is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;
        var width = swap ? source.Height : source.Width;
        var height = swap ? source.Width : source.Height;

        var target = new SKBitmap(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Opaque, source.ColorSpace));
        using var canvas = new SKCanvas(target);
        canvas.Clear(SKColors.White);
        canvas.SetMatrix(OriginMatrix(origin, source.Width, source.Height));
        canvas.DrawBitmap(source, 0, 0, new SKSamplingOptions(SKFilterMode.Nearest, SKMipmapMode.None));
        return target;
    }

    /// <summary>The matrix that maps the stored pixels of a (w x h) image to the displayed ones, for the eight EXIF orientations.</summary>
    internal static SKMatrix OriginMatrix(SKEncodedOrigin origin, int w, int h) => origin switch
    {
        SKEncodedOrigin.TopRight => new SKMatrix(-1, 0, w, 0, 1, 0, 0, 0, 1),
        SKEncodedOrigin.BottomRight => new SKMatrix(-1, 0, w, 0, -1, h, 0, 0, 1),
        SKEncodedOrigin.BottomLeft => new SKMatrix(1, 0, 0, 0, -1, h, 0, 0, 1),
        SKEncodedOrigin.LeftTop => new SKMatrix(0, 1, 0, 1, 0, 0, 0, 0, 1),
        SKEncodedOrigin.RightTop => new SKMatrix(0, -1, h, 1, 0, 0, 0, 0, 1),
        SKEncodedOrigin.RightBottom => new SKMatrix(0, -1, h, -1, 0, w, 0, 0, 1),
        SKEncodedOrigin.LeftBottom => new SKMatrix(0, 1, 0, -1, 0, w, 0, 0, 1),
        _ => SKMatrix.Identity,
    };

    /// <summary>The image itself when it already fits, otherwise a smoothly scaled copy whose long side is <paramref name="maxSide"/>.</summary>
    private static bool NeedsScaling(SKBitmap source, int maxSide) => Math.Max(source.Width, source.Height) > maxSide;

    private static SKBitmap FitWithin(SKBitmap source, int maxSide)
    {
        var longSide = Math.Max(source.Width, source.Height);
        if (longSide <= maxSide)
        {
            return source.Copy() ?? throw new InvalidOperationException("The image could not be copied.");
        }

        var scale = (double)maxSide / longSide;
        var width = Math.Max(1, (int)Math.Round(source.Width * scale));
        var height = Math.Max(1, (int)Math.Round(source.Height * scale));
        var info = new SKImageInfo(width, height, SKColorType.Rgba8888, source.AlphaType, source.ColorSpace);

        return source.Resize(info, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear))
            ?? throw new InvalidOperationException("The image could not be scaled.");
    }

    /// <summary>
    /// Encodes a new JPEG. The pixels are wrapped without a colour space, so the encoder has no profile to embed; Skia's encoder never
    /// writes EXIF, GPS, camera or XMP data.
    /// </summary>
    private static byte[] EncodeJpeg(SKBitmap bitmap, int quality)
    {
        var info = new SKImageInfo(bitmap.Width, bitmap.Height, bitmap.ColorType, SKAlphaType.Opaque);
        using var pixmap = new SKPixmap(info, bitmap.GetPixels(), bitmap.RowBytes);
        using var image = SKImage.FromPixelCopy(pixmap);
        using var encoded = image.Encode(SKEncodedImageFormat.Jpeg, quality)
            ?? throw new InvalidOperationException("The image could not be encoded.");
        return encoded.ToArray();
    }
}
