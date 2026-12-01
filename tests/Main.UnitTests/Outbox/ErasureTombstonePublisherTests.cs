using AIAnimalFind.Contracts.Ai;
using Main.Application.Observability;
using Main.Infrastructure.Outbox;
using Main.UnitTests.TestSupport;
using Microsoft.Extensions.Diagnostics.Metrics.Testing;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace Main.UnitTests.Outbox;

/// <summary>The erasure tombstone path of the dispatcher (FEAT-026, ADR-0038): no listing read, always written, rows closed only after the write.</summary>
public sealed class ErasureTombstonePublisherTests : IDisposable
{
    private readonly TestMeterFactory _meters = new();
    private readonly FakeLogger<ListingStatePublisher> _logger = new();
    private readonly Mock<IListingStateOutboxStore> _store = new(MockBehavior.Strict);
    private readonly Mock<IListingStateWriter> _writer = new(MockBehavior.Strict);
    private readonly FakeTimeProvider _time = new(ListingBuilder.Now);
    private readonly List<ListingStateV1> _written = [];
    private readonly List<IReadOnlyCollection<Guid>> _closed = [];
    private static readonly Guid _listing = Guid.Parse("11111111-2222-3333-4444-555555555555");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _meters.Dispose();

    private ListingStatePublisher Publisher() => new(
        _store.Object,
        _writer.Object,
        Mock.Of<Main.Application.Listings.ChipMatching.IChipMatchQueries>(MockBehavior.Strict),
        Microsoft.Extensions.Options.Options.Create(new Main.Application.Listings.ChipMatching.ChipMatchingOptions()),
        _time,
        new MainMetrics(_meters),
        _logger);

    private void WithPending(params PendingListingState[] rows)
    {
        _store.Setup(s => s.GetPendingAsync(It.IsAny<CancellationToken>())).ReturnsAsync(rows);
        _store.Setup(s => s.MarkDispatchedAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .Callback<IReadOnlyCollection<Guid>, DateTimeOffset, CancellationToken>((ids, _, _) => _closed.Add(ids))
            .Returns(Task.CompletedTask);
    }

    private void WithWriter(ListingStateWriteResult result = ListingStateWriteResult.Written) =>
        _writer.Setup(w => w.WriteAsync(It.IsAny<ListingStateV1>(), It.IsAny<CancellationToken>()))
            .Callback<ListingStateV1, CancellationToken>((document, _) => _written.Add(document))
            .ReturnsAsync(result);

    private static PendingListingState Erased(Guid? listing = null) => new(Guid.NewGuid(), listing ?? _listing, null, ListingBuilder.Now, PendingKind.Erased);

    [Fact]
    [Trait("AC", "FEAT-026/US-1/S1")]
    public async Task Publish_ErasedRow_WritesTheTombstoneWithoutReadingTheListingAndClosesTheRow()
    {
        var row = Erased();
        WithPending(row);
        WithWriter();
        using var counter = new MetricCollector<long>(_meters, MainMetrics.MeterName, "main.erasure.tombstones_written");

        (await Publisher().PublishPendingAsync(Ct)).ShouldBeTrue();

        var document = _written.ShouldHaveSingleItem();
        document.ListingId.ShouldBe(_listing);
        document.Version.ShouldBe(long.MaxValue);
        document.Status.ShouldBe("Deleted");
        _closed.ShouldHaveSingleItem().ShouldBe([row.OutboxId]);
        _store.Verify(s => s.GetListingAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
        _store.Verify(s => s.GetSignalVersionAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
        counter.GetMeasurementSnapshot().Single().Tags["result"].ShouldBe("written");
        _logger.Collector.GetSnapshot().ShouldContain(record => record.Id.Id == 8708);
    }

    [Fact]
    [Trait("AC", "FEAT-026/US-1/S4")]
    public async Task Publish_ErasedRow_StaleWriteIsASuccessAndClosesTheRow()
    {
        WithPending(Erased());
        WithWriter(ListingStateWriteResult.Stale);
        using var counter = new MetricCollector<long>(_meters, MainMetrics.MeterName, "main.erasure.tombstones_written");

        (await Publisher().PublishPendingAsync(Ct)).ShouldBeTrue();

        _closed.ShouldHaveSingleItem();
        counter.GetMeasurementSnapshot().Single().Tags["result"].ShouldBe("stale");
    }

    [Fact]
    [Trait("AC", "FEAT-026/US-4/S1")]
    public async Task Publish_ErasedRow_WriterFails_RowsStayPendingAndThePassReportsNotDelivered()
    {
        WithPending(Erased());
        _writer.Setup(w => w.WriteAsync(It.IsAny<ListingStateV1>(), It.IsAny<CancellationToken>())).ThrowsAsync(new ListingStateWriteException());

        var pass = Publisher().PublishPendingAsync(Ct);
        foreach (var delay in ListingStatePublisher.RetryDelays)
        {
            await Task.Yield();
            _time.Advance(delay);
        }

        (await pass).ShouldBeFalse();
        _closed.ShouldBeEmpty();
        _logger.Collector.GetSnapshot().ShouldContain(record => record.Id.Id == 8706);
    }

    [Fact]
    [Trait("AC", "FEAT-026/BR-5")]
    public async Task Publish_MixedGroup_WritesOnlyTheTombstoneOnceAndClosesAllRows()
    {
        var state = new PendingListingState(Guid.NewGuid(), _listing, "00-trace-00-01", ListingBuilder.Now);
        var erased = Erased();
        WithPending(state, erased);
        WithWriter();

        (await Publisher().PublishPendingAsync(Ct)).ShouldBeTrue();

        _written.ShouldHaveSingleItem().Version.ShouldBe(long.MaxValue);
        _closed.ShouldHaveSingleItem().ShouldBe([state.OutboxId, erased.OutboxId], ignoreOrder: true);
        _store.Verify(s => s.GetListingAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-026/US-1/S3")]
    public async Task Publish_ErasedRowOfAListingThatNeverHadABlob_StillWritesTheTombstone()
    {
        WithPending(Erased());
        WithWriter();

        (await Publisher().PublishPendingAsync(Ct)).ShouldBeTrue();

        _written.ShouldHaveSingleItem().ListingId.ShouldBe(_listing);
    }

    [Fact]
    [Trait("AC", "FEAT-026/US-1/S1")]
    public async Task Publish_SeveralErasedListings_WriteOneTombstoneEach()
    {
        var other = Guid.NewGuid();
        WithPending(Erased(), Erased(other));
        WithWriter();

        (await Publisher().PublishPendingAsync(Ct)).ShouldBeTrue();

        _written.Select(d => d.ListingId).ShouldBe([_listing, other], ignoreOrder: true);
        _closed.Count.ShouldBe(2);
    }

    [Fact]
    [Trait("AC", "FEAT-026/US-4/S3")]
    public async Task Publish_UnreadableErasedRow_IsClosedWithAWarningAndNothingIsWritten()
    {
        var bad = new PendingListingState(Guid.NewGuid(), Guid.Empty, null, ListingBuilder.Now, PendingKind.Unreadable);
        WithPending(bad);

        (await Publisher().PublishPendingAsync(Ct)).ShouldBeTrue();

        _closed.ShouldHaveSingleItem().ShouldBe([bad.OutboxId]);
        _writer.VerifyNoOtherCalls();
        _logger.Collector.GetSnapshot().ShouldContain(record => record.Id.Id == 8710);
    }
}
