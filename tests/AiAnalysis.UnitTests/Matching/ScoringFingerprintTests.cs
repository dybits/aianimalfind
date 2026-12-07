using AiAnalysis.Application.Abstractions;
using AiAnalysis.Application.Matching;
using AiAnalysis.Infrastructure.Storage;
using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Moq;

namespace AiAnalysis.UnitTests.Matching;

/// <summary>FEAT-032 T7: the scoring fingerprint and the control blob store.</summary>
public sealed class ScoringFingerprintTests
{
    private const string Id = "text-embedding-3-small";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    [Trait("AC", "FEAT-032/US-3/S1")]
    public void Compute_IsStable_AndSixteenLowerHexCharacters()
    {
        var first = ScoringFingerprint.Compute(new MatchingOptions(), Id);

        first.ShouldBe(ScoringFingerprint.Compute(new MatchingOptions(), Id));
        first.Length.ShouldBe(16);
        first.All(c => char.IsAsciiDigit(c) || (c >= 'a' && c <= 'f')).ShouldBeTrue();
    }

    public static TheoryData<string> ScoringKeys() =>
    [
        nameof(MatchingOptions.SimilarityFloor), nameof(MatchingOptions.SimilarityCeiling), nameof(MatchingOptions.DistanceStepKm),
        nameof(MatchingOptions.DistanceLossPerStep), nameof(MatchingOptions.LateStepDays), nameof(MatchingOptions.LateLossPerStep),
        nameof(MatchingOptions.EarlyHalfLifeDays), nameof(MatchingOptions.StoredMinScore), nameof(MatchingOptions.TopK), nameof(MatchingOptions.MaxStored),
        nameof(MatchingOptions.MinConflictConfidence), nameof(MatchingOptions.ColourConflictFactor), nameof(MatchingOptions.SizeConflictFactor),
        nameof(MatchingOptions.ColourEvidenceMinConfidence),
    ];

    [Theory]
    [MemberData(nameof(ScoringKeys))]
    [Trait("AC", "FEAT-032/US-3/S1")]
    public void Compute_ChangesWithEveryScoringKey(string key)
    {
        var changed = new MatchingOptions();
        var property = typeof(MatchingOptions).GetProperty(key)!;
        property.SetValue(changed, property.PropertyType == typeof(int) ? (object)((int)property.GetValue(changed)! - 1) : (double)property.GetValue(changed)! + 0.001);

        ScoringFingerprint.Compute(changed, Id).ShouldNotBe(ScoringFingerprint.Compute(new MatchingOptions(), Id));
    }

    [Fact]
    [Trait("AC", "FEAT-032/US-3/S1")]
    public void Compute_IgnoresKeysThatDoNotChangeAScore_AndChangesWithTheEmbeddingId()
    {
        var baseline = ScoringFingerprint.Compute(new MatchingOptions(), Id);

        ScoringFingerprint.Compute(new MatchingOptions { MaxCounterpartRewrites = 77, RescoreBudget = TimeSpan.FromMinutes(7) }, Id).ShouldBe(baseline);
        ScoringFingerprint.Compute(new MatchingOptions(), Id + "/t2").ShouldNotBe(baseline);
    }

    // ---- control store ----

    private static (BlobScoringControlStore Store, Mock<BlobClient> Blob) Store()
    {
        var blob = new Mock<BlobClient>();
        var container = new Mock<BlobContainerClient>();
        container.Setup(c => c.GetBlobClient(BlobScoringControlStore.BlobName)).Returns(blob.Object);
        return (new BlobScoringControlStore(container.Object), blob);
    }

    [Fact]
    [Trait("AC", "FEAT-032/US-3/S1")]
    public async Task Store_RoundTrips_TheStateAsJson_WithoutAnyListingData()
    {
        var (store, blob) = Store();
        var state = new ScoringControlState("0123456789abcdef", 2, Guid.Parse("11111111-2222-3333-4444-555555555555"), false, DateTimeOffset.UnixEpoch);
        BinaryData? written = null;
        blob.Setup(b => b.UploadAsync(It.IsAny<BinaryData>(), It.IsAny<BlobUploadOptions>(), It.IsAny<CancellationToken>()))
            .Callback<BinaryData, BlobUploadOptions, CancellationToken>((data, _, _) => written = data)
            .ReturnsAsync(Response.FromValue(BlobsModelFactory.BlobContentInfo(new ETag("\"e\""), DateTimeOffset.UnixEpoch, null, null, null, null, 0), Mock.Of<Response>()));

        await store.WriteAsync(state, Ct);

        var json = written.ShouldNotBeNull().ToString();
        json.ShouldContain("\"fingerprint\":\"0123456789abcdef\"");
        json.ShouldContain("\"phase\":2");
        json.ShouldContain("\"completed\":false");
        blob.Setup(b => b.DownloadContentAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Response.FromValue(BlobsModelFactory.BlobDownloadResult(written, BlobsModelFactory.BlobDownloadDetails(eTag: new ETag("\"m\""))), Mock.Of<Response>()));

        (await store.ReadAsync(Ct)).ShouldBe(state);
    }

    [Fact]
    [Trait("AC", "FEAT-032/US-3/S1")]
    public async Task Store_MissingOrDamagedBlob_ReadsAsNothingRecorded()
    {
        var (store, blob) = Store();
        blob.Setup(b => b.DownloadContentAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new RequestFailedException(404, "gone"));
        (await store.ReadAsync(Ct)).ShouldBeNull();

        blob.Setup(b => b.DownloadContentAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Response.FromValue(BlobsModelFactory.BlobDownloadResult(BinaryData.FromString("{not json"), BlobsModelFactory.BlobDownloadDetails(eTag: new ETag("\"m\""))), Mock.Of<Response>()));
        (await store.ReadAsync(Ct)).ShouldBeNull();

        blob.Setup(b => b.DownloadContentAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Response.FromValue(BlobsModelFactory.BlobDownloadResult(BinaryData.FromString("{\"phase\":1}"), BlobsModelFactory.BlobDownloadDetails(eTag: new ETag("\"m\""))), Mock.Of<Response>()));
        (await store.ReadAsync(Ct)).ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-032/US-3/S1")]
    public async Task Store_RoundTrips_TheFailureCountsAndThePhase1Marker()
    {
        var (store, blob) = Store();
        var id = Guid.Parse("11111111-2222-3333-4444-555555555555");
        var state = new ScoringControlState("0123456789abcdef", 2, id, false, DateTimeOffset.UnixEpoch, new Dictionary<Guid, int> { [id] = 2 }, true, id);
        BinaryData? written = null;
        blob.Setup(b => b.UploadAsync(It.IsAny<BinaryData>(), It.IsAny<BlobUploadOptions>(), It.IsAny<CancellationToken>()))
            .Callback<BinaryData, BlobUploadOptions, CancellationToken>((data, _, _) => written = data)
            .ReturnsAsync(Response.FromValue(BlobsModelFactory.BlobContentInfo(new ETag("\"e\""), DateTimeOffset.UnixEpoch, null, null, null, null, 0), Mock.Of<Response>()));
        await store.WriteAsync(state, Ct);
        blob.Setup(b => b.DownloadContentAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Response.FromValue(BlobsModelFactory.BlobDownloadResult(written, BlobsModelFactory.BlobDownloadDetails(eTag: new ETag("\"m\""))), Mock.Of<Response>()));

        var read = (await store.ReadAsync(Ct)).ShouldNotBeNull();

        read.Failed.ShouldNotBeNull()[id].ShouldBe(2);
        (read.Phase1Open, read.Phase1Cursor, read.Phase, read.Cursor).ShouldBe((true, id, 2, id));
    }
}
