using System.Text.Json;
using AiAnalysis.Application.Abstractions;
using AiAnalysis.Infrastructure.Storage;
using AIAnimalFind.Contracts.Ai;
using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Moq;

namespace AiAnalysis.UnitTests.Infrastructure;

/// <summary>The thin blob adapters with mocked SDK clients: size caps, not-found handling, names, the marker's keep-the-earlier rule.</summary>
public sealed class BlobAdapterTests
{
    private static readonly Guid _id = Guid.Parse("11111111-2222-3333-4444-555555555555");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static Response<BlobDownloadStreamingResult> Stream(byte[] content, long? declaredLength = null) =>
        Response.FromValue(
            BlobsModelFactory.BlobDownloadStreamingResult(new MemoryStream(content), BlobsModelFactory.BlobDownloadDetails(contentLength: declaredLength ?? content.Length)),
            Mock.Of<Response>());

    private static (BlobContainerClient Container, Mock<BlobClient> Blob) Container(string name)
    {
        var blob = new Mock<BlobClient>();
        var container = new Mock<BlobContainerClient>();
        container.Setup(c => c.GetBlobClient(name)).Returns(blob.Object);
        return (container.Object, blob);
    }

    // ---- state reader ----

    [Fact]
    [Trait("AC", "FEAT-007/US-5/S5")]
    public async Task StateReader_ReadsAndParsesTheDocument()
    {
        var (container, blob) = Container("a.json");
        var document = new ListingStateV1 { SchemaVersion = 1, ListingId = _id, Version = 3, ChangedAt = DateTimeOffset.UnixEpoch, Status = "Deleted" };
        blob.Setup(b => b.DownloadStreamingAsync(It.IsAny<BlobDownloadOptions>(), It.IsAny<CancellationToken>())).ReturnsAsync(Stream(JsonSerializer.SerializeToUtf8Bytes(document, AiContractJson.Options)));

        var read = await new BlobListingStateReader(container).ReadAsync("a.json", Ct);

        read.Status.ShouldBe(StateReadStatus.Read);
        read.Document.ShouldBe(document);
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-5/S5")]
    public async Task StateReader_NotFound_AndTooLargeAndNotJson_AreClassified()
    {
        var (container, blob) = Container("a.json");
        var reader = new BlobListingStateReader(container);

        blob.Setup(b => b.DownloadStreamingAsync(It.IsAny<BlobDownloadOptions>(), It.IsAny<CancellationToken>())).ThrowsAsync(new RequestFailedException(404, "gone"));
        (await reader.ReadAsync("a.json", Ct)).Status.ShouldBe(StateReadStatus.NotFound);

        blob.Setup(b => b.DownloadStreamingAsync(It.IsAny<BlobDownloadOptions>(), It.IsAny<CancellationToken>())).ReturnsAsync(Stream([1], declaredLength: BlobListingStateReader.MaxBytes + 1));
        (await reader.ReadAsync("a.json", Ct)).Status.ShouldBe(StateReadStatus.Invalid);

        blob.Setup(b => b.DownloadStreamingAsync(It.IsAny<BlobDownloadOptions>(), It.IsAny<CancellationToken>())).ReturnsAsync(Stream(new byte[BlobListingStateReader.MaxBytes + 10], declaredLength: 10));
        (await reader.ReadAsync("a.json", Ct)).Status.ShouldBe(StateReadStatus.Invalid);

        blob.Setup(b => b.DownloadStreamingAsync(It.IsAny<BlobDownloadOptions>(), It.IsAny<CancellationToken>())).ReturnsAsync(Stream("not json"u8.ToArray()));
        (await reader.ReadAsync("a.json", Ct)).Status.ShouldBe(StateReadStatus.Invalid);

        blob.Setup(b => b.DownloadStreamingAsync(It.IsAny<BlobDownloadOptions>(), It.IsAny<CancellationToken>())).ReturnsAsync(Stream("null"u8.ToArray()));
        (await reader.ReadAsync("a.json", Ct)).Status.ShouldBe(StateReadStatus.Invalid);
    }

    // ---- photo reader ----

    [Fact]
    [Trait("AC", "FEAT-007/US-1/S7")]
    public async Task PhotoReader_ReturnsTheFullPhoto_OrTheThumbnailWhenTheFullOneIsTooLarge_OrNull()
    {
        var full = new Mock<BlobClient>();
        var thumb = new Mock<BlobClient>();
        var container = new Mock<BlobContainerClient>();
        container.Setup(c => c.GetBlobClient("listings/x/y/full.jpg")).Returns(full.Object);
        container.Setup(c => c.GetBlobClient("listings/x/y/thumb.jpg")).Returns(thumb.Object);
        var reader = new BlobPhotoReader(container.Object);

        full.Setup(b => b.DownloadStreamingAsync(It.IsAny<BlobDownloadOptions>(), It.IsAny<CancellationToken>())).ReturnsAsync(Stream([1, 2, 3]));
        (await reader.ReadAsync("listings/x/y/full.jpg", 100, Ct)).ShouldBe([1, 2, 3]);

        full.Setup(b => b.DownloadStreamingAsync(It.IsAny<BlobDownloadOptions>(), It.IsAny<CancellationToken>())).ReturnsAsync(Stream([1], declaredLength: 101));
        thumb.Setup(b => b.DownloadStreamingAsync(It.IsAny<BlobDownloadOptions>(), It.IsAny<CancellationToken>())).ReturnsAsync(Stream([9, 9]));
        (await reader.ReadAsync("listings/x/y/full.jpg", 100, Ct)).ShouldBe([9, 9]);

        full.Setup(b => b.DownloadStreamingAsync(It.IsAny<BlobDownloadOptions>(), It.IsAny<CancellationToken>())).ThrowsAsync(new RequestFailedException(404, "gone"));
        (await reader.ReadAsync("listings/x/y/full.jpg", 100, Ct)).ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-1/S7")]
    public async Task PhotoReader_RefusesANameThatIsNotAFullPhoto()
    {
        var reader = new BlobPhotoReader(Mock.Of<BlobContainerClient>());

        await Should.ThrowAsync<ArgumentException>(() => reader.ReadAsync("https://evil.example/x.jpg", 100, Ct));
    }

    // ---- results ----

    [Fact]
    [Trait("AC", "FEAT-007/US-5/S2")]
    public async Task ResultsWriter_UsesTheDocumentedNames_AndDeletesBothDocuments()
    {
        BlobAiResultsWriter.MatchesName(_id).ShouldBe("matches/11111111222233334444555555555555.json");
        BlobAiResultsWriter.FlagsName(_id).ShouldBe("flags/11111111222233334444555555555555.json");
        var matches = new Mock<BlobClient>();
        var flags = new Mock<BlobClient>();
        var container = new Mock<BlobContainerClient>();
        container.Setup(c => c.GetBlobClient(BlobAiResultsWriter.MatchesName(_id))).Returns(matches.Object);
        container.Setup(c => c.GetBlobClient(BlobAiResultsWriter.FlagsName(_id))).Returns(flags.Object);
        matches.Setup(b => b.DeleteIfExistsAsync(It.IsAny<DeleteSnapshotsOption>(), It.IsAny<BlobRequestConditions>(), It.IsAny<CancellationToken>())).ReturnsAsync(Response.FromValue(true, Mock.Of<Response>()));
        flags.Setup(b => b.DeleteIfExistsAsync(It.IsAny<DeleteSnapshotsOption>(), It.IsAny<BlobRequestConditions>(), It.IsAny<CancellationToken>())).ReturnsAsync(Response.FromValue(false, Mock.Of<Response>()));

        await new BlobAiResultsWriter(container.Object).DeleteResultsAsync(_id, Ct);

        matches.Verify(b => b.DeleteIfExistsAsync(It.IsAny<DeleteSnapshotsOption>(), It.IsAny<BlobRequestConditions>(), It.IsAny<CancellationToken>()), Times.Once);
        flags.Verify(b => b.DeleteIfExistsAsync(It.IsAny<DeleteSnapshotsOption>(), It.IsAny<BlobRequestConditions>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-2/S1")]
    public async Task ResultsWriter_WritesTheDocumentAsJsonWithTheSourceVersion()
    {
        var blob = new Mock<BlobClient>();
        var container = new Mock<BlobContainerClient>();
        container.Setup(c => c.GetBlobClient(BlobAiResultsWriter.MatchesName(_id))).Returns(blob.Object);
        BinaryData? written = null;
        BlobUploadOptions? options = null;
        blob.Setup(b => b.UploadAsync(It.IsAny<BinaryData>(), It.IsAny<BlobUploadOptions>(), It.IsAny<CancellationToken>()))
            .Callback<BinaryData, BlobUploadOptions, CancellationToken>((data, o, _) => (written, options) = (data, o))
            .ReturnsAsync(Response.FromValue(BlobsModelFactory.BlobContentInfo(new ETag("\"e\""), DateTimeOffset.UnixEpoch, null, null, null, null, 0), Mock.Of<Response>()));

        await new BlobAiResultsWriter(container.Object).WriteMatchesAsync(
            new ListingMatchesV1 { SchemaVersion = 1, ListingId = _id, SourceVersion = 42, ComputedAt = DateTimeOffset.UnixEpoch, AnalysisState = "Pending", Matches = [] }, Ct);

        written.ShouldNotBeNull().ToString().ShouldContain("\"analysisState\":\"Pending\"");
        options.ShouldNotBeNull().HttpHeaders.ContentType.ShouldBe("application/json");
        options.Metadata["sourceVersion"].ShouldBe("42");
    }

    // ---- marker ----

    private static (BlobMaintenanceMarker Marker, Mock<BlobClient> Blob) Marker()
    {
        var (container, blob) = Container(BlobMaintenanceMarker.BlobName);
        return (new BlobMaintenanceMarker(container), blob);
    }

    private static Response<BlobDownloadResult> Marked(DateTimeOffset due) =>
        Response.FromValue(
            BlobsModelFactory.BlobDownloadResult(BinaryData.FromBytes(JsonSerializer.SerializeToUtf8Bytes(new { NextDueAt = due })), BlobsModelFactory.BlobDownloadDetails(eTag: new ETag("\"m\""))),
            Mock.Of<Response>());

    [Fact]
    [Trait("AC", "FEAT-007/US-7/S7")]
    public async Task Marker_NoBlob_IsNull_AndTheFirstDeferralCreatesIt()
    {
        var (marker, blob) = Marker();
        blob.Setup(b => b.DownloadContentAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new RequestFailedException(404, "gone"));
        BlobUploadOptions? options = null;
        blob.Setup(b => b.UploadAsync(It.IsAny<BinaryData>(), It.IsAny<BlobUploadOptions>(), It.IsAny<CancellationToken>()))
            .Callback<BinaryData, BlobUploadOptions, CancellationToken>((_, o, _) => options = o)
            .ReturnsAsync(Response.FromValue(BlobsModelFactory.BlobContentInfo(new ETag("\"e\""), DateTimeOffset.UnixEpoch, null, null, null, null, 0), Mock.Of<Response>()));

        (await marker.GetNextDueAsync(Ct)).ShouldBeNull();
        await marker.SetNextDueAsync(DateTimeOffset.UnixEpoch.AddDays(1), Ct);

        options.ShouldNotBeNull().Conditions.IfNoneMatch.ShouldBe(ETag.All);
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-7/S7")]
    public async Task Marker_KeepsTheEarlierTime_AndReplacesALaterOneWithIfMatch()
    {
        var (marker, blob) = Marker();
        var early = DateTimeOffset.UnixEpoch.AddDays(1);
        blob.Setup(b => b.DownloadContentAsync(It.IsAny<CancellationToken>())).ReturnsAsync(Marked(early));
        var uploads = new List<BlobUploadOptions>();
        blob.Setup(b => b.UploadAsync(It.IsAny<BinaryData>(), It.IsAny<BlobUploadOptions>(), It.IsAny<CancellationToken>()))
            .Callback<BinaryData, BlobUploadOptions, CancellationToken>((_, o, _) => uploads.Add(o))
            .ReturnsAsync(Response.FromValue(BlobsModelFactory.BlobContentInfo(new ETag("\"e\""), DateTimeOffset.UnixEpoch, null, null, null, null, 0), Mock.Of<Response>()));

        await marker.SetNextDueAsync(early.AddDays(1), Ct);
        uploads.ShouldBeEmpty();

        await marker.SetNextDueAsync(early.AddHours(-5), Ct);
        uploads.ShouldHaveSingleItem().Conditions.IfMatch.ShouldBe(new ETag("\"m\""));
        (await marker.GetNextDueAsync(Ct)).ShouldBe(early);
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-7/S7")]
    public async Task Marker_Replace_WritesTheLaterTimeInOneConditionalWrite()
    {
        var (marker, blob) = Marker();
        var early = DateTimeOffset.UnixEpoch.AddDays(1);
        blob.Setup(b => b.DownloadContentAsync(It.IsAny<CancellationToken>())).ReturnsAsync(Marked(early));
        var uploads = new List<BlobUploadOptions>();
        blob.Setup(b => b.UploadAsync(It.IsAny<BinaryData>(), It.IsAny<BlobUploadOptions>(), It.IsAny<CancellationToken>()))
            .Callback<BinaryData, BlobUploadOptions, CancellationToken>((_, o, _) => uploads.Add(o))
            .ReturnsAsync(Response.FromValue(BlobsModelFactory.BlobContentInfo(new ETag("\"e\""), DateTimeOffset.UnixEpoch, null, null, null, null, 0), Mock.Of<Response>()));

        await marker.ReplaceAsync(early.AddDays(3), Ct);

        uploads.ShouldHaveSingleItem().Conditions.IfMatch.ShouldBe(new ETag("\"m\""));
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-7/S7")]
    public async Task Marker_LosingTheRaceEveryTime_ThrowsInsteadOfGivingUpSilently()
    {
        var (marker, blob) = Marker();
        blob.Setup(b => b.DownloadContentAsync(It.IsAny<CancellationToken>())).ReturnsAsync(Marked(DateTimeOffset.UnixEpoch.AddDays(5)));
        blob.Setup(b => b.UploadAsync(It.IsAny<BinaryData>(), It.IsAny<BlobUploadOptions>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new RequestFailedException(412, "precondition"));

        await Should.ThrowAsync<InvalidOperationException>(() => marker.SetNextDueAsync(DateTimeOffset.UnixEpoch.AddDays(1), Ct));

        blob.Verify(b => b.UploadAsync(It.IsAny<BinaryData>(), It.IsAny<BlobUploadOptions>(), It.IsAny<CancellationToken>()), Times.Exactly(3));
    }

    [Fact]
    public async Task Marker_DamagedContent_CountsAsNothingKnown()
    {
        var (marker, blob) = Marker();
        blob.Setup(b => b.DownloadContentAsync(It.IsAny<CancellationToken>())).ReturnsAsync(
            Response.FromValue(BlobsModelFactory.BlobDownloadResult(BinaryData.FromString("{broken"), BlobsModelFactory.BlobDownloadDetails()), Mock.Of<Response>()));

        (await marker.GetNextDueAsync(Ct)).ShouldBeNull();
    }

    // ---- dead letters ----

    [Fact]
    [Trait("AC", "FEAT-007/US-5/S6")]
    public void DeadLetters_ParseNames_TakesOnlyListingStateDocumentsFromTheSubjects()
    {
        const string json =
            """
            [
              {"subject":"/blobServices/default/containers/listing-state/blobs/11111111222233334444555555555555.json","eventType":"Microsoft.Storage.BlobCreated"},
              {"subject":"/blobServices/default/containers/listing-state/blobs/../escape.json"},
              {"subject":"/blobServices/default/containers/photos/blobs/22222222222233334444555555555555.json"},
              {"subject":"/blobServices/default/containers/listing-state/blobs/AAAAAAAA222233334444555555555555.json"},
              {"subject":5},
              7
            ]
            """;

        BlobDeadLetterReader.ParseNames(json).ShouldBe(["11111111222233334444555555555555.json"]);
        BlobDeadLetterReader.ParseNames("{\"subject\":\"/blobServices/default/containers/listing-state/blobs/11111111222233334444555555555555.json\"}").Count.ShouldBe(1);
        BlobDeadLetterReader.ParseNames("not json").ShouldBeEmpty();
    }
}
