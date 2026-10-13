using Main.Application.Abstractions;
using Main.Application.Listings.Photos;
using Main.Application.Results;
using Main.Domain.Listings;
using Main.UnitTests.TestSupport;
using Moq;

namespace Main.UnitTests.Application;

public sealed class GetPhotoHandlerTests
{
    private static readonly Guid _other = Guid.Parse("99999999-0000-0000-0000-000000000009");

    private readonly Mock<IListingQueries> _queries = new(MockBehavior.Strict);
    private readonly Mock<IPhotoStore> _store = new(MockBehavior.Strict);

    private GetPhotoHandler Handler() => new(_queries.Object, _store.Object);

    private void SetupAccess(ListingStatus status, bool isDeleted = false) =>
        _queries.Setup(q => q.GetPhotoAccessAsync(ListingBuilder.ListingId, RowBuilder.Photo, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PhotoAccessRow(ListingBuilder.AuthorId, status, isDeleted));

    private void SetupStore(PhotoSize size, PhotoDownload? download) =>
        _store.Setup(s => s.OpenReadAsync(ListingBuilder.ListingId, RowBuilder.Photo, size, It.IsAny<CancellationToken>())).ReturnsAsync(download);

    private static PhotoDownload Download() => new(new MemoryStream([1, 2, 3]), 3);

    private Task<OperationResult<PhotoContent>> Get(Guid? viewer, PhotoSize size = PhotoSize.Full) =>
        Handler().HandleAsync(ListingBuilder.ListingId, RowBuilder.Photo, size, viewer, TestContext.Current.CancellationToken);

    [Fact]
    [Trait("AC", "FEAT-005/US-5/S4")]
    public async Task Handle_ActiveListing_ServesAnyoneAndAllowsAShortPrivateCache()
    {
        SetupAccess(ListingStatus.Active);
        SetupStore(PhotoSize.Thumb, Download());

        await using var content = (await Get(null, PhotoSize.Thumb)).Value;

        content.PublicCacheable.ShouldBeTrue();
        content.Download.Length.ShouldBe(3);
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-5/S4")]
    [InlineData(ListingStatus.Closed)]
    [InlineData(ListingStatus.Removed)]
    public async Task Handle_ClosedOrRemovedListing_IsNotFoundForThePublicAndNeverReadsTheStore(ListingStatus status)
    {
        SetupAccess(status);

        (await Get(null)).Status.ShouldBe(ResultStatus.NotFound);
        (await Get(_other)).Status.ShouldBe(ResultStatus.NotFound);

        _store.VerifyNoOtherCalls();
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-5/S4")]
    [InlineData(ListingStatus.Closed)]
    [InlineData(ListingStatus.Removed)]
    public async Task Handle_ClosedOrRemovedListing_IsServedToItsAuthorWithoutCaching(ListingStatus status)
    {
        SetupAccess(status);
        SetupStore(PhotoSize.Full, Download());

        await using var content = (await Get(ListingBuilder.AuthorId)).Value;

        content.PublicCacheable.ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-5/S4")]
    public async Task Handle_DeletedListing_IsNotFoundForEveryoneIncludingTheAuthor()
    {
        SetupAccess(ListingStatus.Active, isDeleted: true);

        (await Get(null)).Status.ShouldBe(ResultStatus.NotFound);
        (await Get(ListingBuilder.AuthorId)).Status.ShouldBe(ResultStatus.NotFound);
        _store.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-5/S4")]
    public async Task Handle_UnknownPhotoOrListing_IsNotFound()
    {
        _queries.Setup(q => q.GetPhotoAccessAsync(ListingBuilder.ListingId, RowBuilder.Photo, It.IsAny<CancellationToken>())).ReturnsAsync((PhotoAccessRow?)null);

        (await Get(ListingBuilder.AuthorId)).Status.ShouldBe(ResultStatus.NotFound);
        _store.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-5/S4")]
    public async Task Handle_BlobMissing_IsNotFound()
    {
        SetupAccess(ListingStatus.Active);
        SetupStore(PhotoSize.Full, null);

        (await Get(null)).Status.ShouldBe(ResultStatus.NotFound);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-5/S4")]
    public async Task Handle_StoreUnavailable_IsUnavailableWithTheStableCode()
    {
        SetupAccess(ListingStatus.Active);
        _store.Setup(s => s.OpenReadAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<PhotoSize>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new PhotoStoreUnavailableException());

        var result = await Get(null);

        result.Status.ShouldBe(ResultStatus.Unavailable);
        result.Code.ShouldBe(ResultCodes.PhotoStoreUnavailable);
    }

    [Fact]
    public async Task Content_Dispose_ReleasesTheStoredStream()
    {
        SetupAccess(ListingStatus.Active);
        var stream = new MemoryStream([1]);
        SetupStore(PhotoSize.Full, new PhotoDownload(stream, 1));

        var content = (await Get(null)).Value;
        await content.DisposeAsync();

        stream.CanRead.ShouldBeFalse();
    }
}
