using Main.Application.Listings;
using Main.Application.Photos;
using Main.Infrastructure.Imaging;
using Main.UnitTests.TestSupport;
using Microsoft.Extensions.Options;
using SkiaSharp;

namespace Main.UnitTests.Imaging;

/// <summary>
/// The image pipeline of ADR-0013 on real files generated in memory: what is accepted, what is rejected and why, that no metadata
/// survives, that the EXIF orientation is applied, and that dimension bombs are rejected from their header.
/// </summary>
public sealed class SkiaImageProcessorTests : IDisposable
{
    private static readonly byte[] _forbiddenSegments = [0xE1, 0xE2, 0xE3, 0xE4, 0xE5, 0xE6, 0xE7, 0xE8, 0xE9, 0xEA, 0xEB, 0xEC, 0xED, 0xEE, 0xEF];

    private readonly ImageProcessingGate _gate = new();

    public void Dispose() => _gate.Dispose();

    private SkiaImageProcessor Processor(long maxPhotoBytes = 5L * 1024 * 1024) =>
        new(Options.Create(new ListingsOptions { MaxPhotoBytes = maxPhotoBytes }), _gate);

    private async Task<ImageProcessingResult> ProcessAsync(byte[] file, long maxPhotoBytes = 5L * 1024 * 1024)
    {
        using var stream = new MemoryStream(file);
        return await Processor(maxPhotoBytes).ProcessAsync(stream, TestContext.Current.CancellationToken);
    }

    private async Task<ProcessedImage> ProcessedAsync(byte[] file) =>
        (await ProcessAsync(file)).ShouldBeOfType<ProcessedImage>();

    private static void ShouldBeScaledDown(ProcessedImage result, int originalWidth, int originalHeight)
    {
        var longSide = Math.Max(result.Width, result.Height);
        longSide.ShouldBeLessThanOrEqualTo(SkiaImageProcessor.FullMaxSide);
        longSide.ShouldBeGreaterThan(SkiaImageProcessor.FullMaxSide * 3 / 4);
        ((double)result.Width / result.Height).ShouldBe((double)originalWidth / originalHeight, 0.01);
    }

    private static bool IsRed(SKColor color) => color.Red > 150 && color.Blue < 100;

    private static bool IsBlue(SKColor color) => color.Blue > 150 && color.Red < 100;

    private static void ShouldBeCleanJpeg(byte[] jpeg)
    {
        jpeg[0].ShouldBe((byte)0xFF);
        jpeg[1].ShouldBe((byte)0xD8);
        ImageFixtures.JpegMarkers(jpeg).Intersect(_forbiddenSegments).ShouldBeEmpty("no APP1 to APP15 segment (EXIF, XMP, ICC, IPTC) may survive");
        foreach (var text in new[] { "Exif", "GPS", ImageFixtures.CameraMake, ImageFixtures.CameraModel, "ns.adobe.com", "Jane Doe", "ICC_PROFILE", "Photoshop", "8BIM" })
        {
            ImageFixtures.Contains(jpeg, text).ShouldBeFalse(text);
        }
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-1/S6")]
    [Trait("AC", "FEAT-005/BR-7")]
    [InlineData(1)]
    [InlineData(6)]
    public async Task Process_JpegWithExifGpsAndCameraModel_ProducesCleanJpegs(int orientation)
    {
        var file = ImageFixtures.WithExif(ImageFixtures.Jpeg(), orientation);
        ImageFixtures.Contains(file, ImageFixtures.CameraModel).ShouldBeTrue("the fixture really carries the camera model");

        var result = await ProcessedAsync(file);

        ShouldBeCleanJpeg(result.Full);
        ShouldBeCleanJpeg(result.Thumb);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S6")]
    [Trait("AC", "FEAT-005/BR-7")]
    public async Task Process_XmpIccAndIptcBlocks_AreNotCarriedOver()
    {
        var file = ImageFixtures.WithIptc(ImageFixtures.WithIcc(ImageFixtures.WithXmp(ImageFixtures.WithExif(ImageFixtures.Jpeg()))));
        ImageFixtures.JpegMarkers(file).Intersect(_forbiddenSegments).ShouldNotBeEmpty();

        var result = await ProcessedAsync(file);

        ShouldBeCleanJpeg(result.Full);
        ShouldBeCleanJpeg(result.Thumb);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S6")]
    public async Task Process_PngWithTextChunk_ProducesAJpegWithoutTheText()
    {
        var file = ImageFixtures.PngWithTextChunk(ImageFixtures.Png(), "Comment", "private note of the photographer");
        ImageFixtures.Contains(file, "private note").ShouldBeTrue();

        var result = await ProcessedAsync(file);

        ShouldBeCleanJpeg(result.Full);
        ImageFixtures.Contains(result.Full, "private note").ShouldBeFalse();
        ImageFixtures.Contains(result.Thumb, "private note").ShouldBeFalse();
    }

    [Theory]
    [Trait("AC", "FEAT-005/BR-7")]
    [InlineData("jpeg")]
    [InlineData("png")]
    [InlineData("webp")]
    public async Task Process_AcceptedFormats_ProduceJpegOutput(string format)
    {
        var file = format switch
        {
            "jpeg" => ImageFixtures.Jpeg(),
            "png" => ImageFixtures.Png(),
            _ => ImageFixtures.WebP(),
        };

        var result = await ProcessedAsync(file);

        result.Full.Take(3).ShouldBe([(byte)0xFF, (byte)0xD8, (byte)0xFF]);
        result.Thumb.Take(3).ShouldBe([(byte)0xFF, (byte)0xD8, (byte)0xFF]);
        (result.Width, result.Height).ShouldBe((200, 100));
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-1/S6")]
    [InlineData(1, 200, 100, "left-red")]
    [InlineData(2, 200, 100, "right-red")]
    [InlineData(3, 200, 100, "right-red")]
    [InlineData(4, 200, 100, "left-red")]
    [InlineData(5, 100, 200, "top-red")]
    [InlineData(6, 100, 200, "top-red")]
    [InlineData(7, 100, 200, "bottom-red")]
    [InlineData(8, 100, 200, "bottom-red")]
    public async Task Process_ExifOrientation_IsAppliedToThePixels(int orientation, int expectedWidth, int expectedHeight, string redSide)
    {
        var file = ImageFixtures.WithExif(ImageFixtures.Jpeg(200, 100), orientation);

        var result = await ProcessedAsync(file);

        (result.Width, result.Height).ShouldBe((expectedWidth, expectedHeight));
        using var bitmap = ImageFixtures.Decode(result.Full);
        (bitmap.Width, bitmap.Height).ShouldBe((expectedWidth, expectedHeight));

        var (first, second) = redSide switch
        {
            "left-red" => (bitmap.GetPixel(bitmap.Width / 4, bitmap.Height / 2), bitmap.GetPixel(bitmap.Width * 3 / 4, bitmap.Height / 2)),
            "right-red" => (bitmap.GetPixel(bitmap.Width * 3 / 4, bitmap.Height / 2), bitmap.GetPixel(bitmap.Width / 4, bitmap.Height / 2)),
            "top-red" => (bitmap.GetPixel(bitmap.Width / 2, bitmap.Height / 4), bitmap.GetPixel(bitmap.Width / 2, bitmap.Height * 3 / 4)),
            _ => (bitmap.GetPixel(bitmap.Width / 2, bitmap.Height * 3 / 4), bitmap.GetPixel(bitmap.Width / 2, bitmap.Height / 4)),
        };
        IsRed(first).ShouldBeTrue($"orientation {orientation}: expected red at the {redSide} position, got {first}");
        IsBlue(second).ShouldBeTrue($"orientation {orientation}: expected blue opposite, got {second}");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S6")]
    public async Task Process_Transparency_IsFlattenedOnWhite()
    {
        // Left half red and opaque, right half fully transparent.
        using var bitmap = new SKBitmap(new SKImageInfo(100, 50, SKColorType.Rgba8888, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.Transparent);
            using var red = new SKPaint { Color = new SKColor(255, 0, 0) };
            canvas.DrawRect(0, 0, 50, 50, red);
        }

        var result = await ProcessedAsync(ImageFixtures.Encode(bitmap, SKEncodedImageFormat.Png, 100));

        using var output = ImageFixtures.Decode(result.Full);
        var transparentSide = output.GetPixel(75, 25);
        transparentSide.Red.ShouldBeGreaterThan((byte)245);
        transparentSide.Green.ShouldBeGreaterThan((byte)245);
        transparentSide.Blue.ShouldBeGreaterThan((byte)245);
        IsRed(output.GetPixel(25, 25)).ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-005/BR-7")]
    public async Task Process_LargePhoto_IsBoundedToTheFullAndThumbnailSizes()
    {
        var result = await ProcessedAsync(ImageFixtures.Jpeg(4000, 3000));

        // The JPEG decoder reduces in steps of an eighth (4000 px becomes 2000 px), so the long side is close to, never above, 2048.
        ShouldBeScaledDown(result, 4000, 3000);
        using var full = ImageFixtures.Decode(result.Full);
        using var thumb = ImageFixtures.Decode(result.Thumb);
        Math.Max(full.Width, full.Height).ShouldBeLessThanOrEqualTo(SkiaImageProcessor.FullMaxSide);
        (thumb.Width, thumb.Height).ShouldBe((480, 360));
    }

    [Fact]
    [Trait("AC", "FEAT-005/BR-7")]
    public async Task Process_PortraitPhoto_KeepsTheAspectRatioOfTheLongSide()
    {
        var result = await ProcessedAsync(ImageFixtures.Jpeg(1500, 3000));

        ShouldBeScaledDown(result, 1500, 3000);
        using var thumb = ImageFixtures.Decode(result.Thumb);
        thumb.Height.ShouldBe(480);
        thumb.Width.ShouldBeInRange(238, 242);
    }

    [Fact]
    [Trait("AC", "FEAT-005/BR-7")]
    public async Task Process_SmallPhoto_IsNeverEnlarged()
    {
        var result = await ProcessedAsync(ImageFixtures.Jpeg(300, 200));

        (result.Width, result.Height).ShouldBe((300, 200));
        using var thumb = ImageFixtures.Decode(result.Thumb);
        (thumb.Width, thumb.Height).ShouldBe((300, 200));
    }

    [Fact]
    [Trait("AC", "FEAT-005/BR-7")]
    public async Task Process_LargeButAllowedJpeg_IsDecodedAtReducedSize()
    {
        // 5000 x 3000 = 15 MP: a solid colour compresses to a few KB, so the file passes the size check while the image is large.
        var result = await ProcessedAsync(ImageFixtures.SolidJpeg(5000, 3000));

        ShouldBeScaledDown(result, 5000, 3000);
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-1/S4")]
    [InlineData(20_000, 20_000)]
    [InlineData(9_000, 9_000)]
    [InlineData(16_385, 1)]
    public async Task Process_HeaderClaimingAHugeSize_IsRejectedFromTheHeaderAlone(int width, int height)
    {
        var result = await ProcessAsync(ImageFixtures.PngClaiming(width, height));

        result.ShouldBe(new RejectedImage(PhotoErrorCodes.InvalidImage));
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S4")]
    public async Task Process_ValidPngAboveTheSixteenMegapixelLimit_IsRejectedEvenThoughItCouldBeDecoded()
    {
        // 4200 x 4200 = 17.64 MP of one colour: a few KB on disk, fully decodable, but above the PNG limit.
        var file = ImageFixtures.SolidPng(4200, 4200);
        file.Length.ShouldBeLessThan(1024 * 1024);

        var result = await ProcessAsync(file);

        result.ShouldBe(new RejectedImage(PhotoErrorCodes.InvalidImage));
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S4")]
    public async Task Process_SideAboveTenThousandPixels_IsRejected()
    {
        var result = await ProcessAsync(ImageFixtures.SolidJpeg(10_001, 8));

        result.ShouldBe(new RejectedImage(PhotoErrorCodes.InvalidImage));
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-1/S4")]
    [InlineData(10_000, 1, true)]
    [InlineData(10_001, 1, false)]
    [InlineData(1, 10_001, false)]
    [InlineData(0, 10, false)]
    public void HeaderIsAcceptable_SideLimit(int width, int height, bool accepted)
    {
        SkiaImageProcessor.HeaderIsAcceptable(new SKImageInfo(Math.Max(width, 0), height), ImageKind.Jpeg).ShouldBe(accepted);
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-1/S4")]
    [InlineData(ImageKind.Jpeg, 7000, 7000, true)]
    [InlineData(ImageKind.Jpeg, 7100, 7100, false)]
    [InlineData(ImageKind.WebP, 7000, 7000, true)]
    [InlineData(ImageKind.WebP, 7100, 7100, false)]
    [InlineData(ImageKind.Png, 4000, 4000, true)]
    [InlineData(ImageKind.Png, 4001, 4000, false)]
    public void HeaderIsAcceptable_PixelLimitsPerFormat(ImageKind kind, int width, int height, bool accepted)
    {
        SkiaImageProcessor.HeaderIsAcceptable(new SKImageInfo(width, height), kind).ShouldBe(accepted);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S4")]
    public async Task Process_Gif_IsUnsupportedType()
    {
        (await ProcessAsync(ImageFixtures.Gif())).ShouldBe(new RejectedImage(PhotoErrorCodes.UnsupportedType));
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-1/S4")]
    [InlineData("exe")]
    [InlineData("empty")]
    [InlineData("three-bytes")]
    [InlineData("text")]
    [InlineData("svg")]
    public async Task Process_NotAnImage_IsInvalidImage(string kind)
    {
        var file = kind switch
        {
            "exe" => ImageFixtures.Executable(),
            "empty" => [],
            "three-bytes" => new byte[] { 1, 2, 3 },
            "svg" => "<svg xmlns=\"http://www.w3.org/2000/svg\"><script>alert(1)</script></svg>"u8.ToArray(),
            _ => "just some text, not a picture at all"u8.ToArray(),
        };

        (await ProcessAsync(file)).ShouldBe(new RejectedImage(PhotoErrorCodes.InvalidImage));
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-1/S4")]
    [InlineData("jpeg")]
    [InlineData("png")]
    [InlineData("webp")]
    public async Task Process_TruncatedFile_IsInvalidImage(string format)
    {
        var file = format switch
        {
            "jpeg" => ImageFixtures.Jpeg(800, 600),
            "png" => ImageFixtures.Png(800, 600),
            _ => ImageFixtures.WebP(800, 600),
        };

        (await ProcessAsync(ImageFixtures.Truncated(file))).ShouldBe(new RejectedImage(PhotoErrorCodes.InvalidImage));
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S4")]
    public async Task Process_JpegHeaderWithGarbageBody_IsInvalidImage()
    {
        var file = new byte[2000];
        new Random(1).NextBytes(file);
        file[0] = 0xFF;
        file[1] = 0xD8;
        file[2] = 0xFF;

        (await ProcessAsync(file)).ShouldBe(new RejectedImage(PhotoErrorCodes.InvalidImage));
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S4")]
    [Trait("AC", "FEAT-005/US-8/S2")]
    public async Task Process_MoreBytesThanTheLimit_IsTooLarge()
    {
        var file = ImageFixtures.Jpeg(800, 600);

        (await ProcessAsync(file, maxPhotoBytes: file.Length - 1)).ShouldBe(new RejectedImage(PhotoErrorCodes.TooLarge));
        (await ProcessAsync(file, maxPhotoBytes: file.Length)).ShouldBeOfType<ProcessedImage>();
    }

    [Fact]
    public async Task Process_ReleasesTheGateSlotAfterwards()
    {
        await ProcessAsync(ImageFixtures.Jpeg());
        await ProcessAsync(ImageFixtures.Gif());
        await ProcessAsync(ImageFixtures.Truncated(ImageFixtures.Jpeg(800, 600)));

        _gate.Available.ShouldBe(ImageProcessingGate.DefaultConcurrency);
    }

    [Fact]
    public async Task Process_Cancelled_Throws()
    {
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();
        using var stream = new MemoryStream(ImageFixtures.Jpeg());

        await Should.ThrowAsync<OperationCanceledException>(() => Processor().ProcessAsync(stream, cancellation.Token));
    }

    [Fact]
    public async Task Process_NullStream_Throws()
    {
        await Should.ThrowAsync<ArgumentNullException>(() => Processor().ProcessAsync(null!, TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData(SKEncodedOrigin.TopLeft, 100, 50)]
    [InlineData(SKEncodedOrigin.RightTop, 50, 100)]
    [InlineData(SKEncodedOrigin.LeftBottom, 50, 100)]
    [InlineData(SKEncodedOrigin.BottomRight, 100, 50)]
    public void Orient_SwapsTheSidesForTheFourRotatingOrigins(SKEncodedOrigin origin, int expectedWidth, int expectedHeight)
    {
        using var source = ImageFixtures.Halves(100, 50);

        using var oriented = SkiaImageProcessor.Orient(source, origin);

        (oriented.Width, oriented.Height).ShouldBe((expectedWidth, expectedHeight));
        oriented.AlphaType.ShouldBe(SKAlphaType.Opaque);
    }

    [Fact]
    public void OriginMatrix_UnknownOrigin_IsTheIdentity()
    {
        SkiaImageProcessor.OriginMatrix((SKEncodedOrigin)99, 10, 10).ShouldBe(SKMatrix.Identity);
    }

    [Fact]
    public async Task ReadBounded_StopsAtTheLimit()
    {
        using var within = new MemoryStream(new byte[100]);
        using var over = new MemoryStream(new byte[101]);

        (await SkiaImageProcessor.ReadBoundedAsync(within, 100, TestContext.Current.CancellationToken)).ShouldNotBeNull().Length.ShouldBe(100);
        (await SkiaImageProcessor.ReadBoundedAsync(over, 100, TestContext.Current.CancellationToken)).ShouldBeNull();
    }

    [Theory]
    [InlineData(ImageKind.Jpeg, SKEncodedImageFormat.Jpeg, true)]
    [InlineData(ImageKind.Png, SKEncodedImageFormat.Png, true)]
    [InlineData(ImageKind.WebP, SKEncodedImageFormat.Webp, true)]
    [InlineData(ImageKind.Png, SKEncodedImageFormat.Jpeg, false)]
    [InlineData(ImageKind.Jpeg, SKEncodedImageFormat.Png, false)]
    [InlineData(ImageKind.WebP, SKEncodedImageFormat.Gif, false)]
    [InlineData(ImageKind.Gif, SKEncodedImageFormat.Gif, false)]
    [InlineData(ImageKind.Unknown, SKEncodedImageFormat.Jpeg, false)]
    public void FormatMatches_OnlyWhenTheDecoderAgreesWithTheSniffedKind(ImageKind kind, SKEncodedImageFormat format, bool expected)
    {
        SkiaImageProcessor.FormatMatches(format, kind).ShouldBe(expected);
    }
}
