using AIAnimalFind.Contracts.Ai;
using Main.Application.Observability;
using Main.Domain.Listings;
using Main.Infrastructure.Outbox;
using Main.UnitTests.TestSupport;
using Microsoft.Extensions.Diagnostics.Metrics.Testing;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace Main.UnitTests.Outbox;

/// <summary>One delivery pass of the dispatcher: current row to document, optimistic write, rows closed, bounded retries (ADR-0016).</summary>
public sealed class ListingStatePublisherTests : IDisposable
{
    private readonly TestMeterFactory _meters = new();
    private readonly FakeLogger<ListingStatePublisher> _logger = new();
    private static readonly byte[] _rowVersion = [0, 0, 0, 0, 0, 0, 0, 9];

    private readonly Mock<IListingStateOutboxStore> _store = new(MockBehavior.Strict);
    private readonly Mock<IListingStateWriter> _writer = new(MockBehavior.Strict);
    private readonly FakeTimeProvider _time = new(ListingBuilder.Now);
    private readonly List<ListingStateV1> _written = [];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static Listing Stored()
    {
        var listing = Listing.Create(ListingBuilder.New(photos: 1), ListingBuilder.Now);
        typeof(Listing).GetProperty(nameof(Listing.Version))!.SetValue(listing, _rowVersion);
        return listing;
    }

    private ListingStatePublisher Publisher() => new(
        _store.Object,
        _writer.Object,
        _chip.Object,
        Microsoft.Extensions.Options.Options.Create(new Main.Application.Listings.ChipMatching.ChipMatchingOptions()),
        _time,
        new MainMetrics(_meters),
        _logger);

    public ListingStatePublisherTests()
    {
        _store.Setup(s => s.GetSignalVersionAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync((long?)null);
    }

    private readonly Mock<Main.Application.Listings.ChipMatching.IChipMatchQueries> _chip = new(MockBehavior.Strict);

    public void Dispose() => _meters.Dispose();

    private void WithWriter(ListingStateWriteResult result = ListingStateWriteResult.Written)
    {
        _writer.Setup(w => w.WriteAsync(It.IsAny<ListingStateV1>(), It.IsAny<CancellationToken>()))
            .Callback<ListingStateV1, CancellationToken>((document, _) => _written.Add(document))
            .ReturnsAsync(result);
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-5/S1")]
    public async Task Publish_TwoRowsOfOneListing_WriteOneDocumentFromTheCurrentRowAndCloseBothRows()
    {
        var listing = Stored();
        var rows = new[]
        {
            new PendingListingState(Guid.NewGuid(), listing.Id, null, ListingBuilder.Now),
            new PendingListingState(Guid.NewGuid(), listing.Id, "00-trace-00-01", ListingBuilder.Now.AddSeconds(5)),
        };
        _store.Setup(s => s.GetPendingAsync(It.IsAny<CancellationToken>())).ReturnsAsync(rows);
        _store.Setup(s => s.GetListingAsync(listing.Id, It.IsAny<CancellationToken>())).ReturnsAsync(listing);
        _store.Setup(s => s.MarkDispatchedAsync(It.Is<IReadOnlyCollection<Guid>>(ids => ids.Count == 2), ListingBuilder.Now, It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        WithWriter();

        var done = await Publisher().PublishPendingAsync(Ct);

        done.ShouldBeTrue();
        var document = _written.ShouldHaveSingleItem();
        document.ListingId.ShouldBe(listing.Id);
        document.Version.ShouldBe(9);
        document.TraceParent.ShouldBe("00-trace-00-01");
        _store.VerifyAll();
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-5/S1")]
    public async Task Publish_StaleDocument_IsNotAnErrorAndTheRowsAreClosed()
    {
        var listing = Stored();
        var row = new PendingListingState(Guid.NewGuid(), listing.Id, null, ListingBuilder.Now);
        _store.Setup(s => s.GetPendingAsync(It.IsAny<CancellationToken>())).ReturnsAsync([row]);
        _store.Setup(s => s.GetListingAsync(listing.Id, It.IsAny<CancellationToken>())).ReturnsAsync(listing);
        _store.Setup(s => s.MarkDispatchedAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        WithWriter(ListingStateWriteResult.Stale);

        (await Publisher().PublishPendingAsync(Ct)).ShouldBeTrue();

        _store.Verify(s => s.MarkDispatchedAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-5/S2")]
    public async Task Publish_DeletedListing_WritesATombstone()
    {
        var listing = Stored();
        listing.Delete(ListingBuilder.Now);
        _store.Setup(s => s.GetPendingAsync(It.IsAny<CancellationToken>())).ReturnsAsync([new PendingListingState(Guid.NewGuid(), listing.Id, null, ListingBuilder.Now)]);
        _store.Setup(s => s.GetListingAsync(listing.Id, It.IsAny<CancellationToken>())).ReturnsAsync(listing);
        _store.Setup(s => s.MarkDispatchedAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        WithWriter();

        (await Publisher().PublishPendingAsync(Ct)).ShouldBeTrue();

        var document = _written.ShouldHaveSingleItem();
        document.Status.ShouldBe("Deleted");
        document.PublicLocation.ShouldBeNull();
        document.AuthorRef.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-5/S1")]
    public async Task Publish_AFullPage_IsFollowedByTheNextPageUntilNothingIsLeft()
    {
        var listing = Stored();
        var page = Enumerable.Range(0, IListingStateOutboxStore.PageSize)
            .Select(_ => new PendingListingState(Guid.NewGuid(), listing.Id, null, ListingBuilder.Now))
            .ToList();
        var reads = 0;
        _store.Setup(s => s.GetPendingAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => ++reads == 1 ? page : [new PendingListingState(Guid.NewGuid(), listing.Id, null, ListingBuilder.Now)]);
        _store.Setup(s => s.GetListingAsync(listing.Id, It.IsAny<CancellationToken>())).ReturnsAsync(listing);
        _store.Setup(s => s.MarkDispatchedAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        WithWriter();

        (await Publisher().PublishPendingAsync(Ct)).ShouldBeTrue();

        reads.ShouldBe(2);
        _store.Verify(s => s.MarkDispatchedAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-5/S1")]
    public async Task Publish_NothingPending_TouchesNeitherTheRowNorTheBlob()
    {
        _store.Setup(s => s.GetPendingAsync(It.IsAny<CancellationToken>())).ReturnsAsync([]);

        (await Publisher().PublishPendingAsync(Ct)).ShouldBeTrue();

        _store.Verify(s => s.GetPendingAsync(It.IsAny<CancellationToken>()), Times.Once);
        _store.Verify(s => s.GetListingAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
        _writer.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-5/S1")]
    public async Task Publish_WriteFailsThenSucceeds_RetriesAfterOneSecondAndKeepsTheRowsPendingUntilThen()
    {
        var listing = Stored();
        var row = new PendingListingState(Guid.NewGuid(), listing.Id, null, ListingBuilder.Now);
        _store.Setup(s => s.GetPendingAsync(It.IsAny<CancellationToken>())).ReturnsAsync([row]);
        _store.Setup(s => s.GetListingAsync(listing.Id, It.IsAny<CancellationToken>())).ReturnsAsync(listing);
        _store.Setup(s => s.MarkDispatchedAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        _writer.SetupSequence(w => w.WriteAsync(It.IsAny<ListingStateV1>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new ListingStateWriteException())
            .ReturnsAsync(ListingStateWriteResult.Written);

        var pass = Publisher().PublishPendingAsync(Ct);
        await Task.Yield();
        pass.IsCompleted.ShouldBeFalse();
        _store.Verify(s => s.MarkDispatchedAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Never);

        _time.Advance(TimeSpan.FromSeconds(1));
        (await pass).ShouldBeTrue();

        _store.Verify(s => s.MarkDispatchedAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-5/S1")]
    public async Task Publish_WriteKeepsFailing_WaitsOneFiveAndThirtySecondsThenGivesUpWithTheRowsPending()
    {
        var listing = Stored();
        var row = new PendingListingState(Guid.NewGuid(), listing.Id, null, ListingBuilder.Now);
        _store.Setup(s => s.GetPendingAsync(It.IsAny<CancellationToken>())).ReturnsAsync([row]);
        _store.Setup(s => s.GetListingAsync(listing.Id, It.IsAny<CancellationToken>())).ReturnsAsync(listing);
        _writer.Setup(w => w.WriteAsync(It.IsAny<ListingStateV1>(), It.IsAny<CancellationToken>())).ThrowsAsync(new ListingStateWriteException());

        var pass = Publisher().PublishPendingAsync(Ct);
        foreach (var delay in ListingStatePublisher.RetryDelays)
        {
            await Task.Yield();
            pass.IsCompleted.ShouldBeFalse();
            _time.Advance(delay);
        }

        (await pass).ShouldBeFalse();
        ListingStatePublisher.RetryDelays.ShouldBe([TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(30)]);
        _writer.Verify(w => w.WriteAsync(It.IsAny<ListingStateV1>(), It.IsAny<CancellationToken>()), Times.Exactly(4));
        _store.Verify(s => s.MarkDispatchedAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Publish_OneListingFails_TheOtherIsStillDelivered()
    {
        var bad = Stored();
        var good = Listing.Create(ListingBuilder.New(photos: 1), ListingBuilder.Now);
        typeof(Listing).GetProperty(nameof(Listing.Id))!.SetValue(good, Guid.NewGuid());
        typeof(Listing).GetProperty(nameof(Listing.Version))!.SetValue(good, _rowVersion);
        var rows = new[]
        {
            new PendingListingState(Guid.NewGuid(), bad.Id, null, ListingBuilder.Now),
            new PendingListingState(Guid.NewGuid(), good.Id, null, ListingBuilder.Now),
        };
        _store.Setup(s => s.GetPendingAsync(It.IsAny<CancellationToken>())).ReturnsAsync(rows);
        _store.Setup(s => s.GetListingAsync(bad.Id, It.IsAny<CancellationToken>())).ReturnsAsync(bad);
        _store.Setup(s => s.GetListingAsync(good.Id, It.IsAny<CancellationToken>())).ReturnsAsync(good);
        _store.Setup(s => s.MarkDispatchedAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        _writer.Setup(w => w.WriteAsync(It.Is<ListingStateV1>(d => d.ListingId == bad.Id), It.IsAny<CancellationToken>())).ThrowsAsync(new ListingStateWriteException());
        _writer.Setup(w => w.WriteAsync(It.Is<ListingStateV1>(d => d.ListingId == good.Id), It.IsAny<CancellationToken>())).ReturnsAsync(ListingStateWriteResult.Written);

        var pass = Publisher().PublishPendingAsync(Ct);
        foreach (var delay in ListingStatePublisher.RetryDelays)
        {
            await Task.Yield();
            _time.Advance(delay);
        }

        (await pass).ShouldBeFalse();
        _store.Verify(s => s.MarkDispatchedAsync(It.Is<IReadOnlyCollection<Guid>>(ids => ids.Contains(rows[1].OutboxId)), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.AtLeastOnce);
        _store.Verify(s => s.MarkDispatchedAsync(It.Is<IReadOnlyCollection<Guid>>(ids => ids.Contains(rows[0].OutboxId)), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Publish_DatabaseDown_IsRetriedAndReportsNotDelivered()
    {
        _store.Setup(s => s.GetPendingAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new TimeoutException());

        var pass = Publisher().PublishPendingAsync(Ct);
        foreach (var delay in ListingStatePublisher.RetryDelays)
        {
            await Task.Yield();
            _time.Advance(delay);
        }

        (await pass).ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-016/US-2/S5")]
    [Trait("AC", "FEAT-016/BR-7")]
    public async Task Publish_ListingWithText_RecordsCountersAndLogsCountsOnly()
    {
        var data = ListingBuilder.New(photos: 1, description: "Sentinelword call 555 123 4567 or mail sentinel@example.com") with { Breed = "Beagle", Colour = "https://sentinel.example/x" };
        var listing = Listing.Create(data, ListingBuilder.Now);
        typeof(Listing).GetProperty(nameof(Listing.Version))!.SetValue(listing, _rowVersion);
        _store.Setup(s => s.GetPendingAsync(It.IsAny<CancellationToken>())).ReturnsAsync([new PendingListingState(Guid.NewGuid(), listing.Id, null, ListingBuilder.Now)]);
        _store.Setup(s => s.GetListingAsync(listing.Id, It.IsAny<CancellationToken>())).ReturnsAsync(listing);
        _store.Setup(s => s.MarkDispatchedAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        WithWriter();
        using var sent = new MetricCollector<long>(_meters, MainMetrics.MeterName, "main.ai_text.sent");
        using var empty = new MetricCollector<long>(_meters, MainMetrics.MeterName, "main.ai_text.empty_after_cleaning");
        using var removed = new MetricCollector<long>(_meters, MainMetrics.MeterName, "main.ai_text.removed");

        (await Publisher().PublishPendingAsync(Ct)).ShouldBeTrue();

        sent.GetMeasurementSnapshot().Select(m => m.Tags["field"]).ShouldBe(["description", "breed", "size"], ignoreOrder: true);
        empty.GetMeasurementSnapshot().Single().Tags["field"].ShouldBe("colour");
        removed.GetMeasurementSnapshot().ToDictionary(m => (string)m.Tags["category"]!, m => m.Value)
            .ShouldBe(new Dictionary<string, long> { ["email"] = 1, ["phone"] = 1, ["link"] = 1 });
        var records = _logger.Collector.GetSnapshot();
        records.ShouldContain(record => record.Id.Id == 8760);
        foreach (var record in records)
        {
            record.Message.ShouldNotContain("entinel", Case.Insensitive);
            record.Message.ShouldNotContain("555 123 4567");
            record.Message.ShouldNotContain("5551234567");
            (record.Exception?.Message ?? string.Empty).ShouldNotContain("entinel", Case.Insensitive);
        }

        _written.Single().AuthorText!.Description.ShouldBe("Sentinelword call or mail");
    }
}
