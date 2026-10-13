using Azure;
using Azure.Identity;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Main.Application.Abstractions;
using Main.Infrastructure.Storage;
using Moq;

namespace Main.UnitTests.Storage;

/// <summary>
/// The photo store over mocked Azure SDK clients (their members are virtual): the conditions and content type of an upload, the mapping
/// of every SDK failure to one exception without the SDK message, and the names that are written. Real Blob access with Entra is a
/// manual check of session MA.
/// </summary>
public sealed class BlobPhotoStoreTests
{
    private static readonly Guid _listing = Guid.Parse("ABCDEF01-2345-6789-ABCD-EF0123456789");
    private static readonly Guid _photo = Guid.Parse("00112233-4455-6677-8899-AABBCCDDEEFF");

    private readonly Mock<BlobContainerClient> _container = new(MockBehavior.Strict);
    private readonly Mock<BlobClient> _full = new(MockBehavior.Strict);
    private readonly Mock<BlobClient> _thumb = new(MockBehavior.Strict);

    public BlobPhotoStoreTests()
    {
        _container.Setup(c => c.GetBlobClient(BlobNames.Full(_listing, _photo))).Returns(_full.Object);
        _container.Setup(c => c.GetBlobClient(BlobNames.Thumb(_listing, _photo))).Returns(_thumb.Object);
    }

    private BlobPhotoStore Store() => new(_container.Object);

    private static Response<T> Ok<T>(T value) => Response.FromValue(value, Mock.Of<Response>());

    private static RequestFailedException Failure(int status) => new(status, "storage message with https://account.blob.core.windows.net/photos and a request id");

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S1")]
    [Trait("AC", "FEAT-005/BR-7")]
    public async Task Upload_WritesTheDerivedBlobAsJpegAndNeverOverwrites()
    {
        BlobUploadOptions? captured = null;
        BinaryData? content = null;
        _full.Setup(b => b.UploadAsync(It.IsAny<BinaryData>(), It.IsAny<BlobUploadOptions>(), It.IsAny<CancellationToken>()))
            .Callback<BinaryData, BlobUploadOptions, CancellationToken>((data, options, _) => (content, captured) = (data, options))
            .ReturnsAsync(Ok(BlobsModelFactory.BlobContentInfo(ETag.All, DateTimeOffset.UtcNow, [], null, null, 0)));

        await Store().UploadAsync(_listing, _photo, PhotoSize.Full, new byte[] { 1, 2, 3 }, TestContext.Current.CancellationToken);

        content.ShouldNotBeNull().ToArray().ShouldBe([(byte)1, (byte)2, (byte)3]);
        captured.ShouldNotBeNull().HttpHeaders.ContentType.ShouldBe("image/jpeg");
        captured.Conditions.IfNoneMatch.ShouldBe(ETag.All);
        _container.Verify(c => c.GetBlobClient("listings/abcdef0123456789abcdef0123456789/00112233445566778899aabbccddeeff/full.jpg"), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-005/BR-7")]
    public async Task Upload_Thumbnail_GoesToTheThumbName()
    {
        _thumb.Setup(b => b.UploadAsync(It.IsAny<BinaryData>(), It.IsAny<BlobUploadOptions>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Ok(BlobsModelFactory.BlobContentInfo(ETag.All, DateTimeOffset.UtcNow, [], null, null, 0)));

        await Store().UploadAsync(_listing, _photo, PhotoSize.Thumb, new byte[] { 9 }, TestContext.Current.CancellationToken);

        _thumb.Verify(b => b.UploadAsync(It.IsAny<BinaryData>(), It.IsAny<BlobUploadOptions>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [Trait("AC", "FEAT-005/BR-7")]
    [InlineData(409)]
    [InlineData(412)]
    public async Task Upload_NameAlreadyTaken_IsAConflict(int status)
    {
        _full.Setup(b => b.UploadAsync(It.IsAny<BinaryData>(), It.IsAny<BlobUploadOptions>(), It.IsAny<CancellationToken>())).ThrowsAsync(Failure(status));

        await Should.ThrowAsync<PhotoStoreConflictException>(() =>
            Store().UploadAsync(_listing, _photo, PhotoSize.Full, new byte[] { 1 }, TestContext.Current.CancellationToken));
    }

    [Theory]
    [Trait("AC", "FEAT-005/NFR-Security")]
    [InlineData(403)]
    [InlineData(500)]
    [InlineData(503)]
    [InlineData(429)]
    public async Task Upload_OtherStorageErrors_AreUnavailableWithoutTheSdkMessage(int status)
    {
        _full.Setup(b => b.UploadAsync(It.IsAny<BinaryData>(), It.IsAny<BlobUploadOptions>(), It.IsAny<CancellationToken>())).ThrowsAsync(Failure(status));

        var failure = await Should.ThrowAsync<PhotoStoreUnavailableException>(() =>
            Store().UploadAsync(_listing, _photo, PhotoSize.Full, new byte[] { 1 }, TestContext.Current.CancellationToken));

        failure.Message.ShouldBe("The photo store is unavailable.");
        failure.Message.ShouldNotContain("blob.core.windows.net");
        failure.Message.ShouldNotContain("request id");
    }

    [Fact]
    [Trait("AC", "FEAT-005/NFR-Security")]
    public async Task Upload_NoCredentialAvailable_IsUnavailable()
    {
        _full.Setup(b => b.UploadAsync(It.IsAny<BinaryData>(), It.IsAny<BlobUploadOptions>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new CredentialUnavailableException("az login is required"));

        await Should.ThrowAsync<PhotoStoreUnavailableException>(() =>
            Store().UploadAsync(_listing, _photo, PhotoSize.Full, new byte[] { 1 }, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Upload_ConnectionFailureAndTimeout_AreUnavailable()
    {
        _full.SetupSequence(b => b.UploadAsync(It.IsAny<BinaryData>(), It.IsAny<BlobUploadOptions>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new HttpRequestException("connection refused"))
            .ThrowsAsync(new TaskCanceledException("network timeout"))
            .ThrowsAsync(new IOException("reset"));

        for (var attempt = 0; attempt < 3; attempt++)
        {
            await Should.ThrowAsync<PhotoStoreUnavailableException>(() =>
                Store().UploadAsync(_listing, _photo, PhotoSize.Full, new byte[] { 1 }, TestContext.Current.CancellationToken));
        }
    }

    [Fact]
    public async Task Upload_CancelledByTheCaller_IsNotAStorageFailure()
    {
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();
        _full.Setup(b => b.UploadAsync(It.IsAny<BinaryData>(), It.IsAny<BlobUploadOptions>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new OperationCanceledException(cancellation.Token));

        await Should.ThrowAsync<OperationCanceledException>(() =>
            Store().UploadAsync(_listing, _photo, PhotoSize.Full, new byte[] { 1 }, cancellation.Token));
    }

    [Fact]
    public async Task Upload_AnUnexpectedBug_IsNotHidden()
    {
        _full.Setup(b => b.UploadAsync(It.IsAny<BinaryData>(), It.IsAny<BlobUploadOptions>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("bug"));

        await Should.ThrowAsync<InvalidOperationException>(() =>
            Store().UploadAsync(_listing, _photo, PhotoSize.Full, new byte[] { 1 }, TestContext.Current.CancellationToken));
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-5/S4")]
    public async Task OpenRead_ReturnsTheStreamAndItsLength()
    {
        var bytes = new byte[] { 1, 2, 3, 4 };
        _thumb.Setup(b => b.DownloadStreamingAsync(It.IsAny<BlobDownloadOptions>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Ok(BlobsModelFactory.BlobDownloadStreamingResult(new MemoryStream(bytes), BlobsModelFactory.BlobDownloadDetails(contentLength: bytes.Length))));

        await using var download = await Store().OpenReadAsync(_listing, _photo, PhotoSize.Thumb, TestContext.Current.CancellationToken);

        download.ShouldNotBeNull().Length.ShouldBe(4);
        using var copy = new MemoryStream();
        await download.Content.CopyToAsync(copy, TestContext.Current.CancellationToken);
        copy.ToArray().ShouldBe(bytes);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-5/S4")]
    public async Task OpenRead_MissingBlob_IsNull()
    {
        _full.Setup(b => b.DownloadStreamingAsync(It.IsAny<BlobDownloadOptions>(), It.IsAny<CancellationToken>())).ThrowsAsync(Failure(404));

        (await Store().OpenReadAsync(_listing, _photo, PhotoSize.Full, TestContext.Current.CancellationToken)).ShouldBeNull();
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-5/S4")]
    [InlineData(403)]
    [InlineData(500)]
    public async Task OpenRead_OtherErrors_AreUnavailable(int status)
    {
        _full.Setup(b => b.DownloadStreamingAsync(It.IsAny<BlobDownloadOptions>(), It.IsAny<CancellationToken>())).ThrowsAsync(Failure(status));

        await Should.ThrowAsync<PhotoStoreUnavailableException>(() =>
            Store().OpenReadAsync(_listing, _photo, PhotoSize.Full, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Delete_RemovesBothRenditionsIncludingSnapshots()
    {
        _full.Setup(b => b.DeleteIfExistsAsync(DeleteSnapshotsOption.IncludeSnapshots, null, It.IsAny<CancellationToken>())).ReturnsAsync(Ok(true));
        _thumb.Setup(b => b.DeleteIfExistsAsync(DeleteSnapshotsOption.IncludeSnapshots, null, It.IsAny<CancellationToken>())).ReturnsAsync(Ok(false));

        await Store().DeleteAsync(_listing, _photo, TestContext.Current.CancellationToken);

        _full.Verify(b => b.DeleteIfExistsAsync(DeleteSnapshotsOption.IncludeSnapshots, null, It.IsAny<CancellationToken>()), Times.Once);
        _thumb.Verify(b => b.DeleteIfExistsAsync(DeleteSnapshotsOption.IncludeSnapshots, null, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Delete_WhenTheFirstFails_StillTriesTheSecondAndThenReportsUnavailable()
    {
        _full.Setup(b => b.DeleteIfExistsAsync(DeleteSnapshotsOption.IncludeSnapshots, null, It.IsAny<CancellationToken>())).ThrowsAsync(Failure(500));
        _thumb.Setup(b => b.DeleteIfExistsAsync(DeleteSnapshotsOption.IncludeSnapshots, null, It.IsAny<CancellationToken>())).ReturnsAsync(Ok(true));

        await Should.ThrowAsync<PhotoStoreUnavailableException>(() => Store().DeleteAsync(_listing, _photo, TestContext.Current.CancellationToken));

        _thumb.Verify(b => b.DeleteIfExistsAsync(DeleteSnapshotsOption.IncludeSnapshots, null, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public void IsStorageFailure_ClassifiesTheExceptions()
    {
        var none = CancellationToken.None;
        BlobPhotoStore.IsStorageFailure(Failure(500), none).ShouldBeTrue();
        BlobPhotoStore.IsStorageFailure(new TimeoutException(), none).ShouldBeTrue();
        BlobPhotoStore.IsStorageFailure(new OperationCanceledException(), none).ShouldBeTrue();
        BlobPhotoStore.IsStorageFailure(new AggregateException(new HttpRequestException(), new IOException()), none).ShouldBeTrue();
        BlobPhotoStore.IsStorageFailure(new AggregateException(new HttpRequestException(), new InvalidOperationException()), none).ShouldBeFalse();
        BlobPhotoStore.IsStorageFailure(new ArgumentException(), none).ShouldBeFalse();

        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        BlobPhotoStore.IsStorageFailure(new OperationCanceledException(), cancelled.Token).ShouldBeFalse();
    }
}
