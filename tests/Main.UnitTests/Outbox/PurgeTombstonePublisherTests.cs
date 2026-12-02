using AIAnimalFind.Contracts.Ai;
using Main.Application.Observability;
using Main.Infrastructure.Outbox;
using Main.UnitTests.TestSupport;
using Microsoft.Extensions.Diagnostics.Metrics.Testing;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace Main.UnitTests.Outbox;

/// <summary>The purge tombstone path of the dispatcher (FEAT-028, ADR-0039): no listing read, version-conditional write, an erasure tombstone outranks it, rows closed only after the write.</summary>
public sealed class PurgeTombstonePublisherTests : IDisposable
{
    private static readonly Guid _listing = Guid.Parse("11111111-2222-3333-4444-555555555555");

    private readonly TestMeterFactory _meters = new();
    private readonly FakeLogger<ListingStatePublisher> _logger = new();
    private readonly Mock<IListingStateOutboxStore> _store = new(MockBehavior.Strict);
    private readonly Mock<IListingStateWriter> _writer = new(MockBehavior.Strict);
    private readonly FakeTimeProvider _time = new(ListingBuilder.Now);
    private readonly List<ListingStateV1> _written = [];
    private readonly List<IReadOnlyCollection<Guid>> _closed = [];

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

    private static PendingListingState Purged() => new(Guid.NewGuid(), _listing, null, ListingBuilder.Now, PendingKind.Purged);

    private static PendingListingState Erased() => new(Guid.NewGuid(), _listing, null, ListingBuilder.Now, PendingKind.Erased);

    [Fact]
    [Trait("AC", "FEAT-028/US-1/S1")]
    public async Task Publish_PurgedRow_WritesThePurgeTombstoneWithoutReadingTheListingAndClosesTheRow()
    {
        var row = Purged();
        WithPending(row);
        WithWriter();
        using var counter = new MetricCollector<long>(_meters, MainMetrics.MeterName, "main.purge.tombstones_written");

        (await Publisher().PublishPendingAsync(Ct)).ShouldBeTrue();

        var document = _written.ShouldHaveSingleItem();
        document.ListingId.ShouldBe(_listing);
        document.Version.ShouldBe(ListingStateV1.PurgedVersion);
        document.Status.ShouldBe("Deleted");
        _closed.ShouldHaveSingleItem().ShouldBe([row.OutboxId]);
        _store.Verify(s => s.GetListingAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
        counter.GetMeasurementSnapshot().Single().Tags["result"].ShouldBe("written");
        _logger.Collector.GetSnapshot().ShouldContain(record => record.Id.Id == 8711);
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-1/S5")]
    public async Task Publish_PurgedRow_OverAnErasureTombstone_IsStaleAndStillClosesTheRow()
    {
        WithPending(Purged());
        WithWriter(ListingStateWriteResult.Stale);
        using var counter = new MetricCollector<long>(_meters, MainMetrics.MeterName, "main.purge.tombstones_written");

        (await Publisher().PublishPendingAsync(Ct)).ShouldBeTrue();

        _closed.ShouldHaveSingleItem();
        counter.GetMeasurementSnapshot().Single().Tags["result"].ShouldBe("stale");
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-1/S5")]
    public async Task Publish_PurgedRow_WriterFails_RowStaysPending_AndTheRetriesRun()
    {
        WithPending(Purged());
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
    [Trait("AC", "FEAT-028/US-1/S5")]
    public async Task Publish_BothPendingForOneListing_WritesTheErasureTombstoneOnly_AndClosesBothRows()
    {
        var purged = Purged();
        var erased = Erased();
        WithPending(purged, erased);
        WithWriter();

        (await Publisher().PublishPendingAsync(Ct)).ShouldBeTrue();

        _written.ShouldHaveSingleItem().Version.ShouldBe(long.MaxValue);
        _closed.ShouldHaveSingleItem().ShouldBe([purged.OutboxId, erased.OutboxId], ignoreOrder: true);
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-1/S5")]
    public async Task Publish_PurgedRowWithAStaleStateRow_WritesOnlyThePurgeTombstoneAndClosesBoth()
    {
        var state = new PendingListingState(Guid.NewGuid(), _listing, "00-trace-00-01", ListingBuilder.Now);
        var purged = Purged();
        WithPending(state, purged);
        WithWriter();

        (await Publisher().PublishPendingAsync(Ct)).ShouldBeTrue();

        _written.ShouldHaveSingleItem().Version.ShouldBe(ListingStateV1.PurgedVersion);
        _closed.ShouldHaveSingleItem().ShouldBe([state.OutboxId, purged.OutboxId], ignoreOrder: true);
        _store.Verify(s => s.GetListingAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-1/S1")]
    public void BuildPurged_HasOnlyIdVersionTimeAndStatus()
    {
        var document = ListingStateDocumentBuilder.BuildPurged(_listing, ListingBuilder.Now);

        document.SchemaVersion.ShouldBe(1);
        document.ListingId.ShouldBe(_listing);
        document.Version.ShouldBe(long.MaxValue - 1);
        document.ChangedAt.ShouldBe(ListingBuilder.Now);
        document.Status.ShouldBe("Deleted");
        document.StatusSince.ShouldBeNull();
        document.ListingType.ShouldBeNull();
        document.Species.ShouldBeNull();
        document.OccurredOn.ShouldBeNull();
        document.PublicLocation.ShouldBeNull();
        document.AuthorRef.ShouldBeNull();
        document.Photos.ShouldBeNull();
        document.AuthorText.ShouldBeNull();
        document.AnalysisHold.ShouldBeNull();
        document.TraceParent.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-1/S5")]
    public void PurgeTombstone_IsOlderThanTheErasureTombstone_SoTheWriterKeepsTheErasure()
    {
        ListingStateDocumentBuilder.BuildPurged(_listing, ListingBuilder.Now).Version
            .ShouldBeLessThan(ListingStateDocumentBuilder.BuildErased(_listing, ListingBuilder.Now).Version);
    }
}
