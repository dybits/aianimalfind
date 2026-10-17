namespace Main.Infrastructure.Imaging;

/// <summary>What the first bytes of a file say it is. Names and content types sent by the client are never consulted.</summary>
public enum ImageKind
{
    /// <summary>Not a known image format.</summary>
    Unknown,

    Jpeg,

    Png,

    WebP,

    /// <summary>A GIF: a real image, but not an accepted format.</summary>
    Gif,
}

/// <summary>Recognises the accepted formats by their magic bytes (ADR-0013).</summary>
public static class ImageSniffer
{
    /// <summary>The number of leading bytes <see cref="Sniff"/> needs.</summary>
    public const int HeaderLength = 12;

    private static readonly byte[] _pngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    public static ImageKind Sniff(ReadOnlySpan<byte> header)
    {
        if (header.Length >= 3 && header[0] == 0xFF && header[1] == 0xD8 && header[2] == 0xFF)
        {
            return ImageKind.Jpeg;
        }

        if (header.Length >= _pngSignature.Length && header[.._pngSignature.Length].SequenceEqual(_pngSignature))
        {
            return ImageKind.Png;
        }

        if (header.Length >= 12 && header[..4].SequenceEqual("RIFF"u8) && header[8..12].SequenceEqual("WEBP"u8))
        {
            return ImageKind.WebP;
        }

        if (header.Length >= 6 && (header[..6].SequenceEqual("GIF87a"u8) || header[..6].SequenceEqual("GIF89a"u8)))
        {
            return ImageKind.Gif;
        }

        return ImageKind.Unknown;
    }
}
