using System.Buffers.Binary;
using System.Text;
using SkiaSharp;

namespace Main.UnitTests.TestSupport;

/// <summary>
/// Builds test images in memory (no binary file lives in the repository): real JPEG, PNG and WebP files encoded by Skia, and the
/// metadata and damage that the image pipeline must deal with - an EXIF block with GPS and camera model, XMP, an ICC block, a PNG
/// text chunk, a header that claims a huge size, a truncated file.
/// </summary>
internal static class ImageFixtures
{
    public const string CameraMake = "Contoso";
    public const string CameraModel = "Camera9000";

    /// <summary>A picture whose left half is red and whose right half is blue, so a rotation can be told from the pixels.</summary>
    public static SKBitmap Halves(int width, int height, bool alpha = false)
    {
        var bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Rgba8888, alpha ? SKAlphaType.Premul : SKAlphaType.Opaque));
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(alpha ? SKColors.Transparent : SKColors.White);
        using var red = new SKPaint { Color = new SKColor(255, 0, 0) };
        using var blue = new SKPaint { Color = new SKColor(0, 0, 255) };
        canvas.DrawRect(0, 0, width / 2f, height, red);
        canvas.DrawRect(width / 2f, 0, width - (width / 2f), height, blue);
        return bitmap;
    }

    public static SKBitmap Solid(int width, int height, SKColor color)
    {
        var bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Opaque));
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(color);
        return bitmap;
    }

    public static byte[] Encode(SKBitmap bitmap, SKEncodedImageFormat format, int quality = 90)
    {
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(format, quality);
        return data.ToArray();
    }

    public static byte[] Jpeg(int width = 200, int height = 100)
    {
        using var bitmap = Halves(width, height);
        return Encode(bitmap, SKEncodedImageFormat.Jpeg);
    }

    public static byte[] Png(int width = 200, int height = 100, bool alpha = false)
    {
        using var bitmap = Halves(width, height, alpha);
        return Encode(bitmap, SKEncodedImageFormat.Png, 100);
    }

    public static byte[] WebP(int width = 200, int height = 100)
    {
        using var bitmap = Halves(width, height);
        return Encode(bitmap, SKEncodedImageFormat.Webp);
    }

    public static byte[] SolidPng(int width, int height)
    {
        using var bitmap = Solid(width, height, SKColors.Gray);
        return Encode(bitmap, SKEncodedImageFormat.Png, 100);
    }

    public static byte[] SolidJpeg(int width, int height)
    {
        using var bitmap = Solid(width, height, SKColors.Gray);
        return Encode(bitmap, SKEncodedImageFormat.Jpeg);
    }

    /// <summary>A GIF header (only the signature matters to the sniffer).</summary>
    public static byte[] Gif() => [.. "GIF89a"u8, 0x01, 0x00, 0x01, 0x00, 0x00, 0x00, 0x00, 0x3B];

    /// <summary>The start of a Windows executable: what a ".exe renamed to .jpg" looks like.</summary>
    public static byte[] Executable() => [.. "MZ"u8, 0x90, 0x00, 0x03, 0x00, 0x00, 0x00, 0x04, 0x00, .. new byte[64]];

    public static byte[] Truncated(byte[] file) => file[..(file.Length / 2)];

    // ---------------------------------------------------------------- JPEG metadata

    /// <summary>Inserts an EXIF block (orientation, make, model and GPS coordinates) right after the SOI marker.</summary>
    public static byte[] WithExif(byte[] jpeg, int orientation = 1) =>
        Splice(jpeg, Segment(0xE1, [.. "Exif\0\0"u8, .. Tiff(orientation)]));

    /// <summary>Inserts an XMP packet (APP1) right after the SOI marker.</summary>
    public static byte[] WithXmp(byte[] jpeg) =>
        Splice(jpeg, Segment(0xE1, [.. "http://ns.adobe.com/xap/1.0/\0"u8, .. "<x:xmpmeta><dc:creator>Jane Doe</dc:creator></x:xmpmeta>"u8]));

    /// <summary>Inserts an ICC profile block (APP2) right after the SOI marker; the content is not a real profile.</summary>
    public static byte[] WithIcc(byte[] jpeg) =>
        Splice(jpeg, Segment(0xE2, [.. "ICC_PROFILE\0"u8, 1, 1, .. "not a real profile, only a marker"u8]));

    /// <summary>Inserts a Photoshop IPTC block (APP13) right after the SOI marker.</summary>
    public static byte[] WithIptc(byte[] jpeg) =>
        Splice(jpeg, Segment(0xED, [.. "Photoshop 3.0\0"u8, .. "8BIM caption: private"u8]));

    private static byte[] Splice(byte[] jpeg, byte[] segment) => [.. jpeg[..2], .. segment, .. jpeg[2..]];

    private static byte[] Segment(byte marker, byte[] payload)
    {
        var length = new byte[2];
        BinaryPrimitives.WriteUInt16BigEndian(length, (ushort)(payload.Length + 2));
        return [0xFF, marker, .. length, .. payload];
    }

    /// <summary>A little-endian TIFF structure with IFD0 (make, model, orientation, GPS pointer) and a GPS IFD.</summary>
    private static byte[] Tiff(int orientation)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);

        // Layout (offsets from the start of the TIFF header): header 8, IFD0 at 8 with 4 entries (2 + 4*12 + 4 = 54 bytes) -> data at 62.
        var make = Encoding.ASCII.GetBytes(CameraMake + "\0");
        var model = Encoding.ASCII.GetBytes(CameraModel + "\0");
        const int Ifd0Offset = 8;
        const int Ifd0Size = 2 + (4 * 12) + 4;
        var makeOffset = Ifd0Offset + Ifd0Size;
        var modelOffset = makeOffset + make.Length;
        var gpsOffset = modelOffset + model.Length;

        writer.Write("II"u8);
        writer.Write((ushort)42);
        writer.Write((uint)Ifd0Offset);

        writer.Write((ushort)4);
        Entry(writer, 0x010F, 2, (uint)make.Length, (uint)makeOffset);
        Entry(writer, 0x0110, 2, (uint)model.Length, (uint)modelOffset);
        Entry(writer, 0x0112, 3, 1, (uint)orientation);
        Entry(writer, 0x8825, 4, 1, (uint)gpsOffset);
        writer.Write(0u);

        writer.Write(make);
        writer.Write(model);

        // GPS IFD: LatitudeRef "N", Latitude 54 deg 43 min 24 s, LongitudeRef "E", Longitude 25 deg 19 min 55 s.
        const int GpsSize = 2 + (4 * 12) + 4;
        var latOffset = gpsOffset + GpsSize;
        var lonOffset = latOffset + 24;
        writer.Write((ushort)4);
        Entry(writer, 0x0001, 2, 2, 'N');
        Entry(writer, 0x0002, 5, 3, (uint)latOffset);
        Entry(writer, 0x0003, 2, 2, 'E');
        Entry(writer, 0x0004, 5, 3, (uint)lonOffset);
        writer.Write(0u);

        foreach (var (numerator, denominator) in new[] { (54u, 1u), (43u, 1u), (24u, 1u), (25u, 1u), (19u, 1u), (55u, 1u) })
        {
            writer.Write(numerator);
            writer.Write(denominator);
        }

        writer.Flush();
        return stream.ToArray();
    }

    private static void Entry(BinaryWriter writer, ushort tag, ushort type, uint count, uint value)
    {
        writer.Write(tag);
        writer.Write(type);
        writer.Write(count);
        // Values of up to four bytes (a SHORT orientation, a one-letter ASCII reference) are stored inline in the little-endian value field.
        writer.Write(value);
    }

    // ---------------------------------------------------------------- PNG metadata and damage

    /// <summary>Inserts a <c>tEXt</c> chunk with a keyword and text before the first <c>IDAT</c> chunk.</summary>
    public static byte[] PngWithTextChunk(byte[] png, string keyword, string text)
    {
        var idat = IndexOfChunk(png, "IDAT");
        var chunk = Chunk("tEXt", [.. Encoding.Latin1.GetBytes(keyword), 0, .. Encoding.Latin1.GetBytes(text)]);
        return [.. png[..idat], .. chunk, .. png[idat..]];
    }

    /// <summary>A PNG whose header claims the given size but that holds no pixels: only the header decides what the pipeline does with it.</summary>
    public static byte[] PngClaiming(int width, int height)
    {
        var header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(0, 4), width);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4, 4), height);
        header[8] = 8; // bit depth
        header[9] = 2; // colour type: truecolour

        // 78 9C 03 00 00 00 00 01 is an empty zlib stream.
        return [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, .. Chunk("IHDR", header), .. Chunk("IDAT", [0x78, 0x9C, 0x03, 0x00, 0x00, 0x00, 0x00, 0x01]), .. Chunk("IEND", [])];
    }

    /// <summary>Inserts any chunk before the first <c>IDAT</c> chunk.</summary>
    public static byte[] PngWithChunk(byte[] png, string type, byte[] data)
    {
        var idat = IndexOfChunk(png, "IDAT");
        return [.. png[..idat], .. Chunk(type, data), .. png[idat..]];
    }

    private static int IndexOfChunk(byte[] png, string type)
    {
        var offset = 8;
        while (offset + 8 <= png.Length)
        {
            var length = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(offset, 4));
            if (Encoding.ASCII.GetString(png, offset + 4, 4) == type)
            {
                return offset;
            }

            offset += 12 + length;
        }

        throw new InvalidOperationException("The PNG has no such chunk.");
    }

    private static byte[] Chunk(string type, byte[] data)
    {
        var typeAndData = new byte[4 + data.Length];
        Encoding.ASCII.GetBytes(type).CopyTo(typeAndData, 0);
        data.CopyTo(typeAndData, 4);

        var length = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(length, data.Length);
        var crc = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(crc, Crc32(typeAndData));
        return [.. length, .. typeAndData, .. crc];
    }

    private static uint Crc32(byte[] bytes)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var value in bytes)
        {
            crc ^= value;
            for (var bit = 0; bit < 8; bit++)
            {
                crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320u : crc >> 1;
            }
        }

        return ~crc;
    }

    // ---------------------------------------------------------------- reading the output

    /// <summary>The marker bytes (second byte after <c>FF</c>) of the segments in front of the image data of a JPEG, in order.</summary>
    public static IReadOnlyList<byte> JpegMarkers(byte[] jpeg)
    {
        var markers = new List<byte>();
        var offset = 2;
        while (offset + 4 <= jpeg.Length && jpeg[offset] == 0xFF)
        {
            var marker = jpeg[offset + 1];
            markers.Add(marker);
            if (marker == 0xDA)
            {
                break; // start of scan: the entropy-coded data follows
            }

            offset += 2 + BinaryPrimitives.ReadUInt16BigEndian(jpeg.AsSpan(offset + 2, 2));
        }

        return markers;
    }

    public static bool Contains(byte[] haystack, string text) => haystack.AsSpan().IndexOf(Encoding.ASCII.GetBytes(text)) >= 0;

    public static SKBitmap Decode(byte[] file) => SKBitmap.Decode(file) ?? throw new InvalidOperationException("The test image could not be decoded.");
}
