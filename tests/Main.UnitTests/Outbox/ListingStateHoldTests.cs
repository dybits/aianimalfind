using System.Text.Json;
using AIAnimalFind.Contracts.Ai;
using Main.Application.Listings.ChipMatching;
using Main.Application.Observability;
using Main.Domain.Listings;
using Main.Infrastructure.Outbox;
using Main.UnitTests.TestSupport;
using Microsoft.Extensions.Diagnostics.Metrics.Testing;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace Main.UnitTests.Outbox;

/// <summary>FEAT-017 T8: <c>analysisHold</c>, the signal version, and no author text while held.</summary>
public sealed class ListingStateDocumentBuilderHoldTests
{
    private const string SentinelChip = "SENTINELCHIP123456";

    private static readonly byte[] _rowVersion = [0, 0, 0, 0, 0, 0, 0x07, 0xD1];

    private static Listing Stored(string? chip = SentinelChip)
    {
        var listing = Listing.Create(ListingBuilder.New(photos: 1, chip: chip, description: "Very secret description"), ListingBuilder.Now);
        typeof(Listing).GetProperty(nameof(Listing.Version))!.SetValue(listing, _rowVersion);
        return listing;
    }

    [Theory]
    [Trait("AC", "FEAT-017/US-6/S2")]
    [InlineData(null, 2001)]
    [InlineData(100L, 2001)]
    [InlineData(2001L, 2001)]
    [InlineData(5000L, 5000)]
    public void Version_IsTheMaxOfListingAndSignal(long? signal, long expected)
    {
        var (document, _) = ListingStateDocumentBuilder.BuildWithReport(Stored(), signal, analysisHold: false, ListingBuilder.Now, null);

        document.Version.ShouldBe(expected);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-6/S1")]
    public void Hold_True_OmitsAuthorTextAndSetsFlag()
    {
        var (document, report) = ListingStateDocumentBuilder.BuildWithReport(Stored(), null, analysisHold: true, ListingBuilder.Now, null);

        document.AnalysisHold.ShouldBe(true);
        document.AuthorText.ShouldBeNull();
        report.FieldsSent.ShouldBe(0);
        JsonSerializer.Serialize(document, AiContractJson.Options).ShouldNotContain("Very secret description");
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-6/S1")]
    public void Hold_NeverForClosedRemovedOrDeleted()
    {
        var closed = Stored();
        closed.Close(CloseReason.Reunited, ListingBuilder.Now);
        var removed = Stored();
        removed.Remove("spam", ListingBuilder.Now);
        var deleted = Stored();
        deleted.Delete(ListingBuilder.Now);

        foreach (var listing in new[] { closed, removed, deleted })
        {
            var (document, _) = ListingStateDocumentBuilder.BuildWithReport(listing, null, analysisHold: true, ListingBuilder.Now, null);

            document.AnalysisHold.ShouldBeNull();
        }
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-6/S1")]
    public void Hold_False_DocumentEqualsToday()
    {
        var listing = Stored();

        var today = ListingStateDocumentBuilder.Build(listing, ListingBuilder.Now, "00-trace-01");
        var (withFlag, _) = ListingStateDocumentBuilder.BuildWithReport(listing, null, analysisHold: false, ListingBuilder.Now, "00-trace-01");

        JsonSerializer.Serialize(withFlag, AiContractJson.Options).ShouldBe(JsonSerializer.Serialize(today, AiContractJson.Options));
        JsonSerializer.Serialize(withFlag, AiContractJson.Options).ShouldNotContain("analysisHold");
        withFlag.AuthorText.ShouldNotBeNull().Description.ShouldBe("Very secret description");
    }

    [Theory]
    [Trait("AC", "FEAT-017/US-7/S2")]
    [InlineData(false)]
    [InlineData(true)]
    public void Document_NeverContainsTheChipOrKey(bool hold)
    {
        var (document, _) = ListingStateDocumentBuilder.BuildWithReport(Stored(), 5000, hold, ListingBuilder.Now, null);

        var json = JsonSerializer.Serialize(document, AiContractJson.Options);

        json.ShouldNotContain(SentinelChip, Case.Insensitive);
        json.ShouldNotContain("chip", Case.Insensitive);
    }
}

/// <summary>FEAT-017 T8: when the dispatcher asks the database whether a listing is held, and what a failure does (decision D2).</summary>
public sealed class ListingStatePublisherHoldTests : IDisposable
{
    private static readonly byte[] _rowVersion = [0, 0, 0, 0, 0, 0, 0, 9];

    private readonly TestMeterFactory _meters = new();
    private readonly Mock<IListingStateOutboxStore> _store = new(MockBehavior.Strict);
    private readonly Mock<IListingStateWriter> _writer = new(MockBehavior.Strict);
    private readonly Mock<IChipMatchQueries> _chip = new(MockBehavior.Strict);
    private readonly FakeTimeProvider _time = new(ListingBuilder.Now);
    private readonly List<ListingStateV1> _written = [];

    public void Dispose() => _meters.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static Listing Stored(string? chip)
    {
        var listing = Listing.Create(ListingBuilder.New(photos: 1, chip: chip), ListingBuilder.Now);
        typeof(Listing).GetProperty(nameof(Listing.Version))!.SetValue(listing, _rowVersion);
        return listing;
    }

    private ListingStatePublisher Publisher() => new(
        _store.Object,
        _writer.Object,
        _chip.Object,
        Options.Create(new ChipMatchingOptions()),
        _time,
        new MainMetrics(_meters),
        new FakeLogger<ListingStatePublisher>());

    private void Pending(Listing listing, long? signal = null)
    {
        _store.Setup(s => s.GetPendingAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([new PendingListingState(Guid.NewGuid(), listing.Id, null, ListingBuilder.Now)]);
        _store.Setup(s => s.GetListingAsync(listing.Id, It.IsAny<CancellationToken>())).ReturnsAsync(listing);
        _store.Setup(s => s.GetSignalVersionAsync(listing.Id, It.IsAny<CancellationToken>())).ReturnsAsync(signal);
        _store.Setup(s => s.MarkDispatchedAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        _writer.Setup(w => w.WriteAsync(It.IsAny<ListingStateV1>(), It.IsAny<CancellationToken>()))
            .Callback<ListingStateV1, CancellationToken>((d, _) => _written.Add(d))
            .ReturnsAsync(ListingStateWriteResult.Written);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-6/S1")]
    public async Task Publish_LiveChipMatch_WritesHold()
    {
        var listing = Stored("981020000123456");
        Pending(listing);
        _chip.Setup(c => c.HasLiveChipMatchAsync(listing.Id, It.IsAny<CancellationToken>())).ReturnsAsync(true);
        using var holds = new MetricCollector<long>(_meters, MainMetrics.MeterName, "main.chip.holds_published");

        (await Publisher().PublishPendingAsync(Ct)).ShouldBeTrue();

        var document = _written.ShouldHaveSingleItem();
        document.AnalysisHold.ShouldBe(true);
        document.AuthorText.ShouldBeNull();
        holds.GetMeasurementSnapshot().Count.ShouldBe(1);
    }

    [Theory]
    [Trait("AC", "FEAT-017/US-1/S5")]
    [InlineData(null)]
    [InlineData("12345678")]
    public async Task Publish_NoKey_NeverAsksTheQueries(string? chip)
    {
        var listing = Stored(chip);
        Pending(listing);

        (await Publisher().PublishPendingAsync(Ct)).ShouldBeTrue();

        _written.ShouldHaveSingleItem().AnalysisHold.ShouldBeNull();
        _chip.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-6/S3")]
    public async Task Publish_HoldQueryThrows_PassFails_RowsStayPending()
    {
        var listing = Stored("981020000123456");
        Pending(listing);
        _chip.Setup(c => c.HasLiveChipMatchAsync(listing.Id, It.IsAny<CancellationToken>())).ThrowsAsync(new TimeoutException("db"));

        var task = Publisher().PublishPendingAsync(Ct);
        for (var i = 0; i < 4; i++)
        {
            await Task.Yield();
            _time.Advance(TimeSpan.FromSeconds(31));
        }

        (await task).ShouldBeFalse();
        _written.ShouldBeEmpty();
        _store.Verify(s => s.MarkDispatchedAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-6/S2")]
    public async Task Publish_SignalNewerThanListing_WritesSignalVersion()
    {
        var listing = Stored("981020000123456");
        Pending(listing, signal: 777);
        _chip.Setup(c => c.HasLiveChipMatchAsync(listing.Id, It.IsAny<CancellationToken>())).ReturnsAsync(false);

        (await Publisher().PublishPendingAsync(Ct)).ShouldBeTrue();

        var document = _written.ShouldHaveSingleItem();
        document.Version.ShouldBe(777);
        document.AnalysisHold.ShouldBeNull();
        document.AuthorText.ShouldNotBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-6/S5")]
    public async Task Publish_EditOfAnalysedListingGainingAMatch_WritesHold()
    {
        var listing = Stored("981020000999999");
        Pending(listing);
        _chip.Setup(c => c.HasLiveChipMatchAsync(listing.Id, It.IsAny<CancellationToken>())).ReturnsAsync(true);

        (await Publisher().PublishPendingAsync(Ct)).ShouldBeTrue();

        _written.ShouldHaveSingleItem().AnalysisHold.ShouldBe(true);
        _chip.Verify(c => c.HasLiveChipMatchAsync(listing.Id, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-6/S4")]
    public async Task Publish_ClosedListing_NeverAsksTheQueries()
    {
        var listing = Stored("981020000123456");
        listing.Close(CloseReason.Reunited, ListingBuilder.Now);
        Pending(listing);

        (await Publisher().PublishPendingAsync(Ct)).ShouldBeTrue();

        _written.ShouldHaveSingleItem().AnalysisHold.ShouldBeNull();
        _chip.VerifyNoOtherCalls();
    }
}
