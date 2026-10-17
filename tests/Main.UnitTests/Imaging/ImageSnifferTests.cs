using Main.Infrastructure.Imaging;
using Main.UnitTests.TestSupport;

namespace Main.UnitTests.Imaging;

public sealed class ImageSnifferTests
{
    [Fact]
    [Trait("AC", "FEAT-005/US-1/S4")]
    public void Sniff_Jpeg_IsRecognisedBySoiAndTheNextMarker()
    {
        ImageSniffer.Sniff([0xFF, 0xD8, 0xFF, 0xE0, 0, 0, 0, 0, 0, 0, 0, 0]).ShouldBe(ImageKind.Jpeg);
        ImageSniffer.Sniff(ImageFixtures.Jpeg().AsSpan(0, ImageSniffer.HeaderLength)).ShouldBe(ImageKind.Jpeg);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S4")]
    public void Sniff_Png_IsRecognisedByTheEightByteSignature()
    {
        ImageSniffer.Sniff(ImageFixtures.Png().AsSpan(0, ImageSniffer.HeaderLength)).ShouldBe(ImageKind.Png);
        ImageSniffer.Sniff([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]).ShouldBe(ImageKind.Png);
        ImageSniffer.Sniff([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0B]).ShouldBe(ImageKind.Unknown);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S4")]
    public void Sniff_WebP_NeedsRiffAndTheWebpTag()
    {
        ImageSniffer.Sniff(ImageFixtures.WebP().AsSpan(0, ImageSniffer.HeaderLength)).ShouldBe(ImageKind.WebP);
        ImageSniffer.Sniff([.. "RIFF"u8, 1, 2, 3, 4, .. "WAVE"u8]).ShouldBe(ImageKind.Unknown);
        ImageSniffer.Sniff([.. "RIFF"u8, 1, 2, 3, 4, .. "WEB"u8]).ShouldBe(ImageKind.Unknown);
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-1/S4")]
    [InlineData("GIF87a")]
    [InlineData("GIF89a")]
    public void Sniff_Gif_IsKnownButNotAccepted(string signature)
    {
        ImageSniffer.Sniff(System.Text.Encoding.ASCII.GetBytes(signature + "\0\0\0\0\0\0")).ShouldBe(ImageKind.Gif);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S4")]
    public void Sniff_ExecutableTextAndShortInput_AreUnknown()
    {
        ImageSniffer.Sniff(ImageFixtures.Executable().AsSpan(0, ImageSniffer.HeaderLength)).ShouldBe(ImageKind.Unknown);
        ImageSniffer.Sniff("<svg xmlns=\"http://www.w3.org\">"u8).ShouldBe(ImageKind.Unknown);
        ImageSniffer.Sniff([]).ShouldBe(ImageKind.Unknown);
        ImageSniffer.Sniff([0xFF, 0xD8]).ShouldBe(ImageKind.Unknown);
        ImageSniffer.Sniff([1, 2, 3]).ShouldBe(ImageKind.Unknown);
    }

    [Fact]
    public void Sniff_JpegSignatureWithoutTheThirdMarkerByte_IsUnknown()
    {
        ImageSniffer.Sniff([0xFF, 0xD8, 0x00]).ShouldBe(ImageKind.Unknown);
    }
}
