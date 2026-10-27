using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Main.Application.Abstractions;
using Main.Infrastructure.Storage;
using Moq;

namespace Main.UnitTests.Storage;

/// <summary>Deleting the whole folder of an erased listing (FEAT-010) over mocked SDK clients; real Blob access is a manual check.</summary>
public sealed class BlobPhotoStoreFolderDeleteTests
{
    private const string Prefix = "listings/abcdef0123456789abcdef0123456789/";
    private static readonly Guid _listing = Guid.Parse("ABCDEF01-2345-6789-ABCD-EF0123456789");

    private readonly Mock<BlobContainerClient> _container = new(MockBehavior.Strict);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static Response<T> Ok<T>(T value) => Response.FromValue(value, Mock.Of<Response>());

    private void ListsBlobs(params string[] names)
    {
        var items = names.Select(name => BlobsModelFactory.BlobItem(name)).ToList();
        _container
            .Setup(c => c.GetBlobsAsync(BlobTraits.None, BlobStates.None, Prefix, It.IsAny<CancellationToken>()))
            .Returns(AsyncPageable<BlobItem>.FromPages([Page<BlobItem>.FromValues(items, null, Mock.Of<Response>())]));
    }

    private Mock<BlobClient> Blob(string name, Func<Task<Response<bool>>>? delete = null)
    {
        var blob = new Mock<BlobClient>(MockBehavior.Strict);
        blob.Setup(b => b.DeleteIfExistsAsync(DeleteSnapshotsOption.IncludeSnapshots, null, It.IsAny<CancellationToken>()))
            .Returns(delete ?? (() => Task.FromResult(Ok(true))));
        _container.Setup(c => c.GetBlobClient(name)).Returns(blob.Object);
        return blob;
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-2/S1")]
    public async Task DeleteListingFolder_ListsThePrefixWithTheTrailingSlash_AndDeletesEveryBlobWhateverItsName()
    {
        var names = new[] { Prefix + "p1/full.jpg", Prefix + "p1/thumb.jpg", Prefix + "orphan/other.bin" };
        ListsBlobs(names);
        var blobs = names.Select(name => Blob(name)).ToList();

        await new BlobPhotoStore(_container.Object).DeleteListingFolderAsync(_listing, Ct);

        foreach (var blob in blobs)
        {
            blob.Verify(b => b.DeleteIfExistsAsync(DeleteSnapshotsOption.IncludeSnapshots, null, It.IsAny<CancellationToken>()), Times.Once);
        }
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-2/S1")]
    public async Task DeleteListingFolder_EmptyFolder_IsSuccess_AndDeletesNothing()
    {
        ListsBlobs();

        await new BlobPhotoStore(_container.Object).DeleteListingFolderAsync(_listing, Ct);

        _container.Verify(c => c.GetBlobClient(It.IsAny<string>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-2/S1")]
    public async Task DeleteListingFolder_BlobAlreadyGone_IsSuccess()
    {
        ListsBlobs(Prefix + "p1/full.jpg");
        Blob(Prefix + "p1/full.jpg", () => Task.FromResult(Ok(false)));

        await new BlobPhotoStore(_container.Object).DeleteListingFolderAsync(_listing, Ct);
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-2/S2")]
    public async Task DeleteListingFolder_OneDeleteFails_TheOthersAreStillAttempted_AndOneExceptionWithoutTheSdkMessageIsThrown()
    {
        var names = new[] { Prefix + "a/full.jpg", Prefix + "b/full.jpg" };
        ListsBlobs(names);
        Blob(names[0], () => Task.FromException<Response<bool>>(new RequestFailedException(503, "secret https://account.blob.core.windows.net")));
        var second = Blob(names[1]);

        var failure = await Should.ThrowAsync<PhotoStoreUnavailableException>(() => new BlobPhotoStore(_container.Object).DeleteListingFolderAsync(_listing, Ct));

        failure.Message.ShouldBe("The photo store is unavailable.");
        failure.Message.ShouldNotContain("windows.net");
        second.Verify(b => b.DeleteIfExistsAsync(DeleteSnapshotsOption.IncludeSnapshots, null, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-2/S2")]
    public async Task DeleteListingFolder_ListingFails_IsMappedToUnavailable()
    {
        _container
            .Setup(c => c.GetBlobsAsync(BlobTraits.None, BlobStates.None, Prefix, It.IsAny<CancellationToken>()))
            .Throws(new RequestFailedException(403, "forbidden https://account.blob.core.windows.net"));

        var failure = await Should.ThrowAsync<PhotoStoreUnavailableException>(() => new BlobPhotoStore(_container.Object).DeleteListingFolderAsync(_listing, Ct));

        failure.Message.ShouldNotContain("windows.net");
    }

    [Fact]
    public void ListingFolder_IsThePrefixWithATrailingSlash()
    {
        BlobNames.ListingFolder(_listing).ShouldBe(Prefix);
    }
}
