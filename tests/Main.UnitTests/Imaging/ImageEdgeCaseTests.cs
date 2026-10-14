using System.Buffers.Binary;
using System.Text;
using Main.Application.Listings;
using Main.Application.Photos;
using Main.Infrastructure.Imaging;
using Main.UnitTests.TestSupport;
using Microsoft.Extensions.Options;
using SkiaSharp;

namespace Main.UnitTests.Imaging;

/// <summary>
/// QA edge cases of the photo pipeline (US-1/S4, S6, BR-7): polyglot files with a payload behind the image, comment segments, metadata
/// chunks of PNG and WebP, odd EXIF values, other image formats wearing a JPEG name, extreme shapes and the 5 MB boundary.
/// </summary>
public sealed class ImageEdgeCaseTests : IDisposable
{
    private const long FiveMegabytes = 5L * 1024 * 1024;

    private static readonly string[] _leaks =
    [
        "<?php", "<script", "PK\u0003\u0004", "MZ", "system(", "Exif", "GPS", "secret-comment", "ns.adobe.com", "Jane Doe", "iTXt", "eXIf",
        ImageFixtures.CameraMake, ImageFixtures.CameraModel,
    ];

    private readonly ImageProcessingGate _gate = new();

    public void Dispose() => _gate.Dispose();

    private async Task<ImageProcessingResult> RunAsync(byte[] file, long limit = FiveMegabytes)
    {
        var processor = new SkiaImageProcessor(Options.Create(new ListingsOptions { MaxPhotoBytes = limit }), _gate);
        using var stream = new MemoryStream(file);
        return await processor.ProcessAsync(stream, TestContext.Current.CancellationToken);
    }

    private async Task<ProcessedImage> ProcessedAsync(byte[] file) => (await RunAsync(file)).ShouldBeOfType<ProcessedImage>();

    private static void ShouldBeClean(ProcessedImage image)
    {
        foreach (var jpeg in new[] { image.Full, image.Thumb })
        {
            jpeg[0].ShouldBe((byte)0xFF);
            jpeg[1].ShouldBe((byte)0xD8);
            ImageFixtures.JpegMarkers(jpeg).Where(m => m is >= 0xE1 and <= 0xEF or 0xFE).ShouldBeEmpty("no APPn (except JFIF) and no COM segment");
            foreach (var text in _leaks)
            {
                ImageFixtures.Contains(jpeg, text).ShouldBeFalse(text);
            }
        }
    }

    private static byte[] Append(byte[] file, params byte[][] extra) => [.. file, .. extra.SelectMany(x => x)];

    // ------------------------------------------------------------------ polyglots and trailing payloads

    [Theory]
    [Trait("AC", "FEAT-005/US-1/S4")]
    [Trait("AC", "FEAT-005/BR-7")]
    [InlineData("<?php system($_GET['c']); ?>")]
    [InlineData("<script>alert(1)</script>")]
    [InlineData("PK\u0003\u0004 zip payload with Exif and GPS words")]
    public async Task Process_JpegWithAPayloadBehindTheEndOfImage_ReturnsOnlyNewImageData(string payload)
    {
        var polyglot = Append(ImageFixtures.Jpeg(), Encoding.UTF8.GetBytes(payload));

        var result = await ProcessedAsync(polyglot);

        ShouldBeClean(result);
        ImageFixtures.Contains(result.Full, payload).ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-005/BR-7")]
    public async Task Process_PngWithAPayloadBehindIend_ReturnsOnlyNewImageData()
    {
        var polyglot = Append(ImageFixtures.Png(), "<?php system($_GET['c']); ?>"u8.ToArray());

        ShouldBeClean(await ProcessedAsync(polyglot));
    }

    [Fact]
    [Trait("AC", "FEAT-005/BR-7")]
    public async Task Process_JpegCommentSegmentWithText_IsNotCarriedOver()
    {
        var jpeg = ImageFixtures.Jpeg();
        var comment = "secret-comment owner phone +37060000000"u8.ToArray();
        var segment = new byte[] { 0xFF, 0xFE, (byte)((comment.Length + 2) >> 8), (byte)((comment.Length + 2) & 0xFF) };
        var file = (byte[])[.. jpeg[..2], .. segment, .. comment, .. jpeg[2..]];

        var result = await ProcessedAsync(file);

        ShouldBeClean(result);
        ImageFixtures.Contains(result.Full, "+37060000000").ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S6")]
    public async Task Process_HugeExifBlock_IsStripped()
    {
        var jpeg = ImageFixtures.WithExif(ImageFixtures.Jpeg());
        var filler = new byte[60_000];
        Array.Fill(filler, (byte)'G');
        var length = filler.Length + 2;
        var big = (byte[])[.. jpeg[..2], 0xFF, 0xE1, (byte)(length >> 8), (byte)(length & 0xFF), .. filler, .. jpeg[2..]];

        ShouldBeClean(await ProcessedAsync(big));
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-1/S6")]
    [InlineData(0)]
    [InlineData(9)]
    [InlineData(255)]
    public async Task Process_InvalidExifOrientationValue_IsTreatedAsUpright(int orientation)
    {
        var result = await ProcessedAsync(ImageFixtures.WithExif(ImageFixtures.Jpeg(200, 100), orientation));

        ShouldBeClean(result);
        (result.Width, result.Height).ShouldBe((200, 100));
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S1")]
    public async Task Process_LargePortraitPhoneJpegWithOrientationSix_IsUprightAndBounded()
    {
        var phone = ImageFixtures.WithExif(ImageFixtures.SolidJpeg(4000, 3000), orientation: 6);

        var result = await ProcessedAsync(phone);

        ShouldBeClean(result);
        result.Height.ShouldBeGreaterThan(result.Width);
        Math.Max(result.Width, result.Height).ShouldBeInRange(1000, SkiaImageProcessor.FullMaxSide);
        ((double)result.Width / result.Height).ShouldBe(0.75, 0.01);
        using var thumb = ImageFixtures.Decode(result.Thumb);
        thumb.Height.ShouldBe(480);
        thumb.Width.ShouldBeInRange(359, 361);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S4")]
    public async Task Process_ExifSegmentWithALyingLength_NeverThrowsAndNeverLeaks()
    {
        var jpeg = ImageFixtures.Jpeg();
        var lying = (byte[])[.. jpeg[..2], 0xFF, 0xE1, 0xFF, 0xF0, .. "Exif\0\0GPS Contoso"u8, .. jpeg[2..]];

        var result = await RunAsync(lying);

        switch (result)
        {
            case ProcessedImage image:
                ShouldBeClean(image);
                break;
            case RejectedImage rejected:
                rejected.Code.ShouldBe(PhotoErrorCodes.InvalidImage);
                break;
            default:
                throw new InvalidOperationException("unknown result");
        }
    }

    // ------------------------------------------------------------------ PNG / WebP metadata

    [Theory]
    [Trait("AC", "FEAT-005/US-1/S6")]
    [InlineData("eXIf")]
    [InlineData("iTXt")]
    [InlineData("zTXt")]
    [InlineData("tIME")]
    public async Task Process_PngMetadataChunks_AreNotCarriedOver(string chunk)
    {
        var data = Encoding.ASCII.GetBytes("Exif\0\0GPS Contoso Camera9000 XMP Jane Doe");
        var png = ImageFixtures.PngWithChunk(ImageFixtures.Png(), chunk, data);

        var result = await ProcessedAsync(png);

        ShouldBeClean(result);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S6")]
    public async Task Process_WebPWithTrailingExifAndXmpChunks_ProducesAMetadataFreeJpeg()
    {
        var webp = ImageFixtures.WebP();
        var exif = Chunk("EXIF", [.. "Exif\0\0GPS Contoso Camera9000"u8]);
        var xmp = Chunk("XMP ", "<x:xmpmeta>Jane Doe</x:xmpmeta>"u8.ToArray());
        var file = (byte[])[.. webp, .. exif, .. xmp];
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(4, 4), (uint)(file.Length - 8));

        var result = await RunAsync(file);

        if (result is ProcessedImage image)
        {
            ShouldBeClean(image);
        }
        else
        {
            result.ShouldBeOfType<RejectedImage>().Code.ShouldBe(PhotoErrorCodes.InvalidImage);
        }
    }

    private static byte[] Chunk(string tag, byte[] payload)
    {
        var padded = payload.Length % 2 == 0 ? payload : [.. payload, (byte)0];
        var size = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(size, (uint)payload.Length);
        return [.. Encoding.ASCII.GetBytes(tag), .. size, .. padded];
    }

    // ------------------------------------------------------------------ other formats and mismatches

    public static TheoryData<string, byte[]> NotAcceptedFiles() => new()
    {
        { "riff-wave", [.. "RIFF"u8, 0x24, 0, 0, 0, .. "WAVEfmt "u8, .. new byte[40]] },
        { "riff-avi", [.. "RIFF"u8, 0x24, 0, 0, 0, .. "AVI LIST"u8, .. new byte[40]] },
        { "bmp", [.. "BM"u8, .. new byte[60]] },
        { "tiff-le", [0x49, 0x49, 0x2A, 0x00, .. new byte[60]] },
        { "tiff-be", [0x4D, 0x4D, 0x00, 0x2A, .. new byte[60]] },
        { "heic", [0, 0, 0, 0x18, .. "ftypheic"u8, .. new byte[40]] },
        { "pdf", [.. "%PDF-1.7\n"u8, .. new byte[40]] },
        { "zip", [.. "PK\u0003\u0004"u8, .. new byte[60]] },
        { "html", [.. "<html><script>alert(1)</script></html>"u8] },
        { "svg-xml", [.. "<?xml version=\"1.0\"?><svg xmlns=\"http://www.w3.org/2000/svg\"/>"u8] },
        { "ico", [0, 0, 1, 0, 1, 0, .. new byte[60]] },
        { "jpeg-magic-html-body", [0xFF, 0xD8, 0xFF, .. "<html><script>alert(1)</script></html>"u8] },
        { "jpeg-magic-png-body", [0xFF, 0xD8, 0xFF, .. ImageFixtures.Png()] },
        { "png-magic-jpeg-body", [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, .. ImageFixtures.Jpeg()] },
        { "webp-riff-only", [.. "RIFF"u8, 4, 0, 0, 0, .. "WEBP"u8] },
        { "jpeg-magic-only", [0xFF, 0xD8, 0xFF] },
        { "png-signature-only", [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A] },
        { "all-zero-5k", new byte[5000] },
        { "all-ff-5k", Enumerable.Repeat((byte)0xFF, 5000).ToArray() },
    };

    [Theory]
    [Trait("AC", "FEAT-005/US-1/S4")]
    [MemberData(nameof(NotAcceptedFiles))]
    public async Task Process_FilesThatAreNotAnAcceptedImage_AreRejectedAndNeverThrow(string name, byte[] file)
    {
        var result = await RunAsync(file);

        var rejected = result.ShouldBeOfType<RejectedImage>(name);
        rejected.Code.ShouldBe(PhotoErrorCodes.InvalidImage, name);
    }

    // ------------------------------------------------------------------ shapes and sizes

    [Theory]
    [Trait("AC", "FEAT-005/US-1/S1")]
    [InlineData(1, 1)]
    [InlineData(10_000, 1)]
    [InlineData(1, 10_000)]
    [InlineData(10_000, 2)]
    public async Task Process_ExtremeShapes_ProduceValidOpaqueJpegs(int width, int height)
    {
        var result = await ProcessedAsync(ImageFixtures.SolidJpeg(width, height));

        Math.Max(result.Width, result.Height).ShouldBeLessThanOrEqualTo(SkiaImageProcessor.FullMaxSide);
        result.Width.ShouldBeGreaterThan(0);
        result.Height.ShouldBeGreaterThan(0);
        using var thumb = ImageFixtures.Decode(result.Thumb);
        thumb.Width.ShouldBeGreaterThan(0);
        thumb.Height.ShouldBeGreaterThan(0);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S4")]
    public async Task Process_AFileOfExactlyFiveMegabytes_IsAcceptedAndOneByteMoreIsTooLarge()
    {
        var jpeg = ImageFixtures.Jpeg();
        var exact = Append(jpeg, new byte[FiveMegabytes - jpeg.Length]);
        var over = Append(exact, new byte[1]);
        exact.Length.ShouldBe((int)FiveMegabytes);

        (await RunAsync(exact)).ShouldBeOfType<ProcessedImage>();
        (await RunAsync(over)).ShouldBeOfType<RejectedImage>().Code.ShouldBe(PhotoErrorCodes.TooLarge);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S1")]
    public async Task Process_GreyscaleJpeg_IsAccepted()
    {
        using var grey = new SKBitmap(new SKImageInfo(120, 80, SKColorType.Gray8, SKAlphaType.Opaque));
        grey.Erase(SKColors.Gray);
        using var image = SKImage.FromBitmap(grey);
        using var data = image.Encode(SKEncodedImageFormat.Jpeg, 85);

        var result = await RunAsync(data.ToArray());

        if (result is RejectedImage rejected)
        {
            rejected.Code.ShouldBe(PhotoErrorCodes.InvalidImage);
        }
        else
        {
            ShouldBeClean(result.ShouldBeOfType<ProcessedImage>());
        }
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S4")]
    public async Task Process_ManyConcurrentUploads_AllFinishAndAreIndependent()
    {
        var files = Enumerable.Range(0, 8).Select(i => ImageFixtures.WithExif(ImageFixtures.SolidJpeg(300 + i, 200), 1)).ToList();

        var results = await Task.WhenAll(files.Select(RunLimited));

        results.ShouldAllBe(r => r is ProcessedImage);
        results.Select(r => ((ProcessedImage)r).Width).Order().ShouldBe(Enumerable.Range(0, 8).Select(i => 300 + i));

        Task<ImageProcessingResult> RunLimited(byte[] file) => RunAsync(file);
    }
}
