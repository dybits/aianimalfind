using Main.Application.Abstractions;
using Main.Infrastructure.Storage;

namespace Main.UnitTests.Storage;

public sealed class BlobNamesTests
{
    private static readonly Guid _listing = Guid.Parse("ABCDEF01-2345-6789-ABCD-EF0123456789");
    private static readonly Guid _photo = Guid.Parse("00112233-4455-6677-8899-AABBCCDDEEFF");

    [Fact]
    [Trait("AC", "FEAT-005/BR-7")]
    public void Full_IsListingsSlashListingSlashPhotoSlashFullJpgInLowercaseN()
    {
        BlobNames.Full(_listing, _photo).ShouldBe("listings/abcdef0123456789abcdef0123456789/00112233445566778899aabbccddeeff/full.jpg");
    }

    [Fact]
    [Trait("AC", "FEAT-005/BR-7")]
    public void Thumb_IsTheSameFolderWithThumbJpg()
    {
        BlobNames.Thumb(_listing, _photo).ShouldBe("listings/abcdef0123456789abcdef0123456789/00112233445566778899aabbccddeeff/thumb.jpg");
    }

    [Theory]
    [Trait("AC", "FEAT-005/BR-7")]
    [InlineData(PhotoSize.Full, "full.jpg")]
    [InlineData(PhotoSize.Thumb, "thumb.jpg")]
    public void Name_Sizes_MapToTheTwoFileNames(PhotoSize size, string file)
    {
        BlobNames.Name(_listing, _photo, size).ShouldEndWith("/" + file);
    }

    [Fact]
    [Trait("AC", "FEAT-005/BR-7")]
    public void Name_OnlyDigitsLowercaseHexSlashesDotsAndTheFixedWords()
    {
        BlobNames.Full(_listing, _photo).ShouldMatch("^listings/[0-9a-f]{32}/[0-9a-f]{32}/full\\.jpg$");
        BlobNames.Thumb(Guid.NewGuid(), Guid.NewGuid()).ShouldMatch("^listings/[0-9a-f]{32}/[0-9a-f]{32}/thumb\\.jpg$");
    }

    [Fact]
    public void Name_UnknownSize_Throws()
    {
        Should.Throw<ArgumentOutOfRangeException>(() => BlobNames.Name(_listing, _photo, (PhotoSize)9));
    }
}
