using System.Text;
using System.Text.Json;
using AIAnimalFind.Contracts.Ai;
using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Main.Application.Listings.Matches;
using Main.Infrastructure.Storage;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace Main.UnitTests.Storage;

/// <summary>FEAT-017 T11: the bounded, never-throwing read of the AI result document.</summary>
public sealed class BlobAiResultsReaderTests
{
    private static readonly Guid _listing = Guid.Parse("11111111-2222-3333-4444-555555555555");
    private static readonly Guid _counterpart = Guid.Parse("66666666-7777-8888-9999-000000000000");

    private readonly Mock<BlobContainerClient> _container = new(MockBehavior.Strict);
    private readonly Mock<BlobClient> _blob = new(MockBehavior.Strict);
    private readonly FakeTimeProvider _time = new(DateTimeOffset.UnixEpoch);
    private readonly FakeLogger<BlobAiResultsReader> _logger = new();

    public BlobAiResultsReaderTests()
    {
        _container.Setup(c => c.GetBlobClient($"matches/{_listing:N}.json")).Returns(_blob.Object);
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private BlobAiResultsReader Reader() => new(_container.Object, _time, _logger);

    private static Response<T> Ok<T>(T value) => Response.FromValue(value, Mock.Of<Response>());

    private void Returns(byte[] bytes) =>
        _blob.Setup(b => b.DownloadStreamingAsync(It.IsAny<BlobDownloadOptions>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Ok(BlobsModelFactory.BlobDownloadStreamingResult(new MemoryStream(bytes), BlobsModelFactory.BlobDownloadDetails(contentLength: bytes.Length))));

    private static byte[] Json(ListingMatchesV1 document) => JsonSerializer.SerializeToUtf8Bytes(document, AiContractJson.Options);

    private static ListingMatchesV1 Document(IReadOnlyList<ListingMatchItemV1>? matches = null, int schema = 1, Guid? listingId = null) => new()
    {
        SchemaVersion = schema,
        ListingId = listingId ?? _listing,
        SourceVersion = 5,
        ComputedAt = DateTimeOffset.UnixEpoch,
        AnalysisState = "Analysed",
        Notice = "DifferentAnimalPhoto",
        Matches = matches ?? [],
    };

    private void AssertLogIsClean()
    {
        foreach (var record in _logger.Collector.GetSnapshot())
        {
            record.Id.Id.ShouldBe(8781);
            record.Message.ShouldNotContain("blob.core.windows.net");
            record.Message.ShouldNotContain("request id");
            record.Exception.ShouldBeNull();
        }
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-9/S1")]
    public async Task Read_ValidDocument_ReturnsIt()
    {
        Returns(Json(Document([new ListingMatchItemV1(_counterpart, 0.81, "Under1Km", 3, ["SameSpecies", "Nearby"])])));

        var read = await Reader().ReadMatchesAsync(_listing, Ct);

        read.Status.ShouldBe(AiResultsStatus.Read);
        read.Document!.AnalysisState.ShouldBe("Analysed");
        read.Document.Notice.ShouldBe("DifferentAnimalPhoto");
        var item = read.Document.Matches.ShouldHaveSingleItem();
        item.CounterpartListingId.ShouldBe(_counterpart);
        item.Score.ShouldBe(0.81);
        item.Reasons.ShouldBe(["SameSpecies", "Nearby"]);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-9/S5")]
    public async Task Read_AsksForAtMost64KBPlusOne()
    {
        BlobDownloadOptions? captured = null;
        _blob.Setup(b => b.DownloadStreamingAsync(It.IsAny<BlobDownloadOptions>(), It.IsAny<CancellationToken>()))
            .Callback<BlobDownloadOptions, CancellationToken>((o, _) => captured = o)
            .ReturnsAsync(Ok(BlobsModelFactory.BlobDownloadStreamingResult(new MemoryStream(Json(Document())), BlobsModelFactory.BlobDownloadDetails())));

        await Reader().ReadMatchesAsync(_listing, Ct);

        captured!.Range.Offset.ShouldBe(0);
        captured.Range.Length.ShouldBe(BlobAiResultsReader.MaxBytes + 1);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-9/S5")]
    public async Task Read_NotFound_NotFound()
    {
        _blob.Setup(b => b.DownloadStreamingAsync(It.IsAny<BlobDownloadOptions>(), It.IsAny<CancellationToken>())).ThrowsAsync(new RequestFailedException(404, "missing"));

        (await Reader().ReadMatchesAsync(_listing, Ct)).Status.ShouldBe(AiResultsStatus.NotFound);
        _logger.Collector.GetSnapshot().ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-9/S5")]
    public async Task Read_Over64KB_Unreadable()
    {
        Returns(new byte[BlobAiResultsReader.MaxBytes + 1]);

        (await Reader().ReadMatchesAsync(_listing, Ct)).Status.ShouldBe(AiResultsStatus.Unreadable);
        AssertLogIsClean();
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-9/S5")]
    public async Task Read_InvalidJson_Unreadable()
    {
        Returns(Encoding.UTF8.GetBytes("{ not json"));

        (await Reader().ReadMatchesAsync(_listing, Ct)).Status.ShouldBe(AiResultsStatus.Unreadable);
        _logger.Collector.GetSnapshot().ShouldHaveSingleItem().Message.ShouldNotContain("not json");
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-9/S5")]
    public async Task Read_SchemaTwo_Unreadable()
    {
        Returns(Json(Document(schema: 2)));

        (await Reader().ReadMatchesAsync(_listing, Ct)).Status.ShouldBe(AiResultsStatus.Unreadable);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-9/S5")]
    public async Task Read_ListingIdMismatch_Unreadable()
    {
        Returns(Json(Document(listingId: Guid.NewGuid())));

        (await Reader().ReadMatchesAsync(_listing, Ct)).Status.ShouldBe(AiResultsStatus.Unreadable);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-9/S5")]
    public async Task Read_UnknownReasonCodeOrBand_DroppedNotFailed()
    {
        Returns(Json(Document(
        [
            new ListingMatchItemV1(_counterpart, 0.8, "Under1Km", 1, ["SameSpecies"]),
            new ListingMatchItemV1(Guid.NewGuid(), 0.8, "Under1Km", 1, ["Telepathy"]),
            new ListingMatchItemV1(Guid.NewGuid(), 0.8, "Near", 1, ["SameSpecies"]),
            new ListingMatchItemV1(Guid.NewGuid(), 1.5, "Under1Km", 1, ["SameSpecies"]),
        ])));

        var read = await Reader().ReadMatchesAsync(_listing, Ct);

        read.Status.ShouldBe(AiResultsStatus.Read);
        read.Document!.Matches.Select(m => m.CounterpartListingId).ShouldBe([_counterpart]);
    }

    [Fact]
    [Trait("AC", "FEAT-032/US-2/S1")]
    public async Task Read_EntriesWithTheConflictCodes_AreKept_AndRecomputedIsMapped()
    {
        var entries = new[]
        {
            new ListingMatchItemV1(_counterpart, 0.12, "Under1Km", 1, ["SameSpecies", "DifferentColour", "DifferentSize"]),
        };
        Returns(Json(Document(entries) with { Recomputed = true }));

        var read = await Reader().ReadMatchesAsync(_listing, Ct);

        var document = read.Document.ShouldNotBeNull();
        document.Matches.ShouldHaveSingleItem().Reasons.ShouldBe(["SameSpecies", "DifferentColour", "DifferentSize"]);
        document.Recomputed.ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-032/US-3/S4")]
    public async Task Read_NoRecomputedMember_ReadsAsFalse()
    {
        Returns(Json(Document([new ListingMatchItemV1(_counterpart, 0.9, "Under1Km", 1, ["SameSpecies"])])));

        var read = await Reader().ReadMatchesAsync(_listing, Ct);

        read.Document.ShouldNotBeNull().Recomputed.ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-9/S5")]
    public async Task Read_Timeout_Unreadable()
    {
        _blob.Setup(b => b.DownloadStreamingAsync(It.IsAny<BlobDownloadOptions>(), It.IsAny<CancellationToken>()))
            .Returns<BlobDownloadOptions, CancellationToken>(async (_, token) =>
            {
                _time.Advance(TimeSpan.FromSeconds(6));
                await Task.Delay(Timeout.Infinite, token);
                throw new InvalidOperationException("unreachable");
            });

        (await Reader().ReadMatchesAsync(_listing, Ct)).Status.ShouldBe(AiResultsStatus.Unreadable);
        AssertLogIsClean();
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-9/S5")]
    public async Task Read_CallerCancelled_Rethrows()
    {
        using var cts = new CancellationTokenSource();
        _blob.Setup(b => b.DownloadStreamingAsync(It.IsAny<BlobDownloadOptions>(), It.IsAny<CancellationToken>()))
            .Returns<BlobDownloadOptions, CancellationToken>(async (_, token) =>
            {
                await cts.CancelAsync();
                await Task.Delay(Timeout.Infinite, token);
                throw new InvalidOperationException("unreachable");
            });

        await Should.ThrowAsync<OperationCanceledException>(() => Reader().ReadMatchesAsync(_listing, cts.Token));
    }

    [Theory]
    [Trait("AC", "FEAT-017/US-9/S5")]
    [InlineData(403)]
    [InlineData(500)]
    public async Task Read_StorageFailure_Unreadable_NoMessageInLog(int status)
    {
        _blob.Setup(b => b.DownloadStreamingAsync(It.IsAny<BlobDownloadOptions>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new RequestFailedException(status, "storage message with https://account.blob.core.windows.net/ai-results and a request id"));

        (await Reader().ReadMatchesAsync(_listing, Ct)).Status.ShouldBe(AiResultsStatus.Unreadable);
        AssertLogIsClean();
    }
}
