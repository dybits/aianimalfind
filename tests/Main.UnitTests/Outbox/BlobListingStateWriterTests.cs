using AIAnimalFind.Contracts.Ai;
using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Main.Infrastructure.Outbox;
using Main.Infrastructure.Storage;
using Moq;

namespace Main.UnitTests.Outbox;

/// <summary>The conditional write of the state document: newer wins, a lost race is re-read and retried (ADR-0016).</summary>
public sealed class BlobListingStateWriterTests
{
    private static readonly Guid _listingId = Guid.Parse("11111111-2222-3333-4444-555555555555");

    private readonly Mock<BlobClient> _blob = new();
    private readonly List<BlobUploadOptions> _uploads = [];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static ListingStateV1 Document(long version) => new()
    {
        SchemaVersion = 1,
        ListingId = _listingId,
        Version = version,
        ChangedAt = DateTimeOffset.UnixEpoch,
        Status = "Deleted",
    };

    private BlobListingStateWriter Writer()
    {
        var container = new Mock<BlobContainerClient>();
        container.Setup(c => c.GetBlobClient("11111111222233334444555555555555.json")).Returns(_blob.Object);
        return new BlobListingStateWriter(container.Object);
    }

    private static Response<BlobProperties> Properties(string etag, string? version) =>
        Response.FromValue(
            BlobsModelFactory.BlobProperties(
                eTag: new ETag(etag),
                metadata: version is null ? new Dictionary<string, string>() : new Dictionary<string, string> { ["version"] = version }),
            Mock.Of<Response>());

    private void SetupProperties(params object[] answers)
    {
        var sequence = _blob.SetupSequence(b => b.GetPropertiesAsync(It.IsAny<BlobRequestConditions>(), It.IsAny<CancellationToken>()));
        foreach (var answer in answers)
        {
            _ = answer switch
            {
                Response<BlobProperties> properties => sequence.ReturnsAsync(properties),
                Exception exception => sequence.ThrowsAsync(exception),
                _ => throw new InvalidOperationException(),
            };
        }
    }

    private void Capture() =>
        _blob.Setup(b => b.UploadAsync(It.IsAny<BinaryData>(), It.IsAny<BlobUploadOptions>(), It.IsAny<CancellationToken>()))
            .Callback<BinaryData, BlobUploadOptions, CancellationToken>((_, options, _) => _uploads.Add(options))
            .ReturnsAsync(Response.FromValue(BlobsModelFactory.BlobContentInfo(new ETag("\"new\""), DateTimeOffset.UnixEpoch, null, null, null, null, 0), Mock.Of<Response>()));

    [Fact]
    [Trait("AC", "FEAT-007/US-5/S1")]
    public async Task Write_NewBlob_UsesIfNoneMatchAnyAndStoresTheVersionInMetadata()
    {
        SetupProperties(new RequestFailedException(404, "gone"));
        Capture();

        var result = await Writer().WriteAsync(Document(7), Ct);

        result.ShouldBe(ListingStateWriteResult.Written);
        var options = _uploads.ShouldHaveSingleItem();
        options.Conditions.IfNoneMatch.ShouldBe(ETag.All);
        options.Conditions.IfMatch.ShouldBeNull();
        options.Metadata["version"].ShouldBe("7");
        options.HttpHeaders.ContentType.ShouldBe("application/json");
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-5/S1")]
    public async Task Write_NewerThanStored_UsesIfMatchOnTheReadEtag()
    {
        SetupProperties(Properties("\"abc\"", "5"));
        Capture();

        var result = await Writer().WriteAsync(Document(7), Ct);

        result.ShouldBe(ListingStateWriteResult.Written);
        _uploads.ShouldHaveSingleItem().Conditions.IfMatch.ShouldBe(new ETag("\"abc\""));
    }

    [Theory]
    [InlineData("7")]
    [InlineData("9")]
    [Trait("AC", "FEAT-007/US-5/S1")]
    public async Task Write_StoredIsAsNewOrNewer_DoesNothing(string storedVersion)
    {
        SetupProperties(Properties("\"abc\"", storedVersion));
        Capture();

        var result = await Writer().WriteAsync(Document(7), Ct);

        result.ShouldBe(ListingStateWriteResult.Stale);
        _uploads.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-5/S1")]
    public async Task Write_StoredWithoutVersionMetadata_IsOverwritten()
    {
        SetupProperties(Properties("\"abc\"", null));
        Capture();

        (await Writer().WriteAsync(Document(7), Ct)).ShouldBe(ListingStateWriteResult.Written);
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-5/S1")]
    public async Task Write_LostRace412_ReadsAgainAndStopsWhenTheWinnerIsNewer()
    {
        SetupProperties(Properties("\"a\"", "5"), Properties("\"b\"", "8"));
        _blob.Setup(b => b.UploadAsync(It.IsAny<BinaryData>(), It.IsAny<BlobUploadOptions>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new RequestFailedException(412, "precondition"));

        var result = await Writer().WriteAsync(Document(7), Ct);

        result.ShouldBe(ListingStateWriteResult.Stale);
        _blob.Verify(b => b.UploadAsync(It.IsAny<BinaryData>(), It.IsAny<BlobUploadOptions>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-5/S1")]
    public async Task Write_Always412_GivesUpAfterThreeAttemptsWithoutLeakingTheStorageMessage()
    {
        _blob.Setup(b => b.GetPropertiesAsync(It.IsAny<BlobRequestConditions>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Properties("\"a\"", "1"));
        _blob.Setup(b => b.UploadAsync(It.IsAny<BinaryData>(), It.IsAny<BlobUploadOptions>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new RequestFailedException(412, "secret storage detail"));

        var exception = await Should.ThrowAsync<ListingStateWriteException>(() => Writer().WriteAsync(Document(7), Ct));

        exception.Message.ShouldNotContain("secret");
        _blob.Verify(b => b.UploadAsync(It.IsAny<BinaryData>(), It.IsAny<BlobUploadOptions>(), It.IsAny<CancellationToken>()), Times.Exactly(BlobListingStateWriter.MaxAttempts));
    }

    [Fact]
    public async Task Write_StorageUnavailable_IsMappedWithoutTheSdkMessage()
    {
        _blob.Setup(b => b.GetPropertiesAsync(It.IsAny<BlobRequestConditions>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new RequestFailedException(503, "secret storage detail"));

        var exception = await Should.ThrowAsync<ListingStateWriteException>(() => Writer().WriteAsync(Document(7), Ct));

        exception.Message.ShouldNotContain("secret");
    }

    [Fact]
    public void BlobName_IsTheListingIdInFormatNWithJsonExtension()
    {
        BlobListingStateWriter.BlobName(_listingId).ShouldBe("11111111222233334444555555555555.json");
    }

    [Fact]
    [Trait("AC", "FEAT-026/US-1/S2")]
    public async Task Write_ErasureTombstone_StoresLongMaxValueAndOverwritesALowerStoredVersion()
    {
        SetupProperties(Properties("\"abc\"", "5"));
        Capture();

        var result = await Writer().WriteAsync(Document(ListingStateV1.ErasedVersion), Ct);

        result.ShouldBe(ListingStateWriteResult.Written);
        _uploads.ShouldHaveSingleItem().Metadata["version"].ShouldBe("9223372036854775807");
    }

    [Fact]
    [Trait("AC", "FEAT-026/BR-5")]
    public async Task Write_AfterTheErasureTombstone_AnyLowerVersionIsStale()
    {
        SetupProperties(Properties("\"abc\"", "9223372036854775807"));
        Capture();

        var result = await Writer().WriteAsync(Document(long.MaxValue - 1), Ct);

        result.ShouldBe(ListingStateWriteResult.Stale);
        _uploads.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-026/US-1/S4")]
    public async Task Write_ErasureTombstoneAgain_IsStale()
    {
        SetupProperties(Properties("\"abc\"", "9223372036854775807"));
        Capture();

        (await Writer().WriteAsync(Document(ListingStateV1.ErasedVersion), Ct)).ShouldBe(ListingStateWriteResult.Stale);
    }
}
