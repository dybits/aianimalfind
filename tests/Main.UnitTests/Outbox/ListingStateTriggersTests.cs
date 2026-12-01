using Main.Application.Listings.Close;
using Main.Application.Listings.Delete;
using Main.Application.Listings.Reopen;
using Main.Application.Moderation;
using Main.Application.Results;
using Main.Domain.Listings;
using Main.Infrastructure.Outbox;
using Main.UnitTests.TestSupport;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Testing;
using Moq;

namespace Main.UnitTests.Outbox;

/// <summary>Which commands write a <c>ListingStateChangedV1</c> outbox row (and signal the dispatcher), and which do not (ADR-0016 section 4).</summary>
public sealed class ListingStateTriggersTests : IDisposable
{
    private readonly ManageListingFixture _manage = new();
    private readonly ModerationFixture _moderation = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        _manage.Dispose();
        _moderation.Dispose();
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-5/S1")]
    public async Task Close_WritesOneRowAndSignalsAfterTheCommit()
    {
        _manage.WithTransaction(ManageListingFixture.StoredListing());
        var handler = new CloseListingHandler(
            new CloseListingValidator(), _manage.UnitOfWork.Object, _manage.Listings.Object, _manage.Lifecycle.Object, _manage.Outbox.Object, _manage.Signal.Object, _manage.FanOut(), _manage.Time, new FakeLogger<CloseListingHandler>());

        var result = await handler.HandleAsync(new CloseListingCommand(ListingBuilder.AuthorId, ListingBuilder.ListingId, CloseReason.Reunited), Ct);

        result.Status.ShouldBe(ResultStatus.Ok);
        _manage.OutboxRows.ShouldBe([ListingBuilder.ListingId]);
        _manage.Signal.Verify(s => s.Notify(), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-5/S1")]
    public async Task Close_OfSomeoneElsesListing_WritesNoRowAndSendsNoSignal()
    {
        _manage.WithTransaction(ManageListingFixture.StoredListing(authorId: Guid.NewGuid()));
        var handler = new CloseListingHandler(
            new CloseListingValidator(), _manage.UnitOfWork.Object, _manage.Listings.Object, _manage.Lifecycle.Object, _manage.Outbox.Object, _manage.Signal.Object, _manage.FanOut(), _manage.Time, new FakeLogger<CloseListingHandler>());

        var result = await handler.HandleAsync(new CloseListingCommand(ListingBuilder.AuthorId, ListingBuilder.ListingId, CloseReason.Reunited), Ct);

        result.Status.ShouldBe(ResultStatus.NotFound);
        _manage.OutboxRows.ShouldBeEmpty();
        _manage.Signal.Verify(s => s.Notify(), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-5/S1")]
    public async Task Reopen_WritesOneRowAndSignals()
    {
        var closed = ManageListingFixture.StoredListing();
        closed.Close(CloseReason.Reunited, ListingBuilder.Now);
        _manage.WithTransaction(closed);
        _manage.Quota.Setup(q => q.GetAsync(ListingBuilder.AuthorId, It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).ReturnsAsync(new Main.Application.Abstractions.ListingQuota(0, null, 1));
        var handler = new ReopenListingHandler(
            _manage.UnitOfWork.Object, _manage.Listings.Object, _manage.Quota.Object, _manage.Outbox.Object, _manage.Signal.Object, _manage.Time,
            Microsoft.Extensions.Options.Options.Create(_manage.Options), new FakeLogger<ReopenListingHandler>());

        var result = await handler.HandleAsync(new ReopenListingCommand(ListingBuilder.AuthorId, ListingBuilder.ListingId), Ct);

        result.Status.ShouldBe(ResultStatus.Ok);
        _manage.OutboxRows.ShouldBe([ListingBuilder.ListingId]);
        _manage.Signal.Verify(s => s.Notify(), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-5/S2")]
    public async Task Delete_WritesOneRowAndSignals()
    {
        _manage.WithTransaction(ManageListingFixture.StoredListing(photos: 1)).WithDeletes();
        var handler = new DeleteListingHandler(
            _manage.UnitOfWork.Object, _manage.Listings.Object, _manage.Lifecycle.Object, _manage.Store.Object, _manage.Outbox.Object, _manage.Signal.Object, _manage.FanOut(), _manage.Time, new FakeLogger<DeleteListingHandler>());

        var result = await handler.HandleAsync(new DeleteListingCommand(ListingBuilder.AuthorId, ListingBuilder.ListingId), Ct);

        result.Status.ShouldBe(ResultStatus.Ok);
        _manage.OutboxRows.ShouldBe([ListingBuilder.ListingId]);
        _manage.Signal.Verify(s => s.Notify(), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-5/S1")]
    public async Task ModeratorRemove_WritesOneRowAndSignals()
    {
        var listing = ModerationFixture.StoredListing();
        _moderation.WithStored(listing).WithStaffView(listing);

        var result = await _moderation.Remove().HandleAsync(ModerationFixture.Command(), Ct);

        result.Status.ShouldBe(ResultStatus.Ok);
        _moderation.OutboxRows.ShouldBe([listing.Id]);
        _moderation.Signal.Verify(s => s.Notify(), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-5/S1")]
    public async Task ModeratorRestore_WritesOneRowAndSignals()
    {
        var listing = ModerationFixture.StoredListing(ListingStatus.Removed);
        _moderation.WithStored(listing).WithStaffView(listing);

        var result = await _moderation.Restore().HandleAsync(ModerationFixture.Command(), Ct);

        result.Status.ShouldBe(ResultStatus.Ok);
        _moderation.OutboxRows.ShouldBe([listing.Id]);
        _moderation.Signal.Verify(s => s.Notify(), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-5/S1")]
    public async Task DismissingReports_WritesNoRowAndSendsNoSignal()
    {
        var listing = ModerationFixture.StoredListing();
        _moderation.WithStored(listing, [ModerationFixture.OpenReport()]).WithStaffView(listing);

        var result = await _moderation.Dismiss().HandleAsync(ModerationFixture.Command(), Ct);

        result.Status.ShouldBe(ResultStatus.Ok);
        _moderation.OutboxRows.ShouldBeEmpty();
        _moderation.Signal.Verify(s => s.Notify(), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-5/S1")]
    public async Task Dispatcher_StartupSweepAndOneSignal_RunOnePassEach()
    {
        var publisherRuns = 0;
        var services = new ServiceCollection();
        var store = new Mock<IListingStateOutboxStore>();
        var writer = new Mock<IListingStateWriter>();
        store.Setup(s => s.GetPendingAsync(It.IsAny<CancellationToken>()))
            .Callback(() => Interlocked.Increment(ref publisherRuns))
            .ReturnsAsync([]);
        services.AddSingleton(store.Object);
        services.AddSingleton(writer.Object);
        services.AddSingleton(new Mock<Main.Application.Listings.ChipMatching.IChipMatchQueries>().Object);
        services.AddOptions<Main.Application.Listings.ChipMatching.ChipMatchingOptions>();
        services.AddSingleton(TimeProvider.System);
        services.AddLogging();
        services.AddSingleton<System.Diagnostics.Metrics.IMeterFactory>(new TestMeterFactory());
        services.AddSingleton<Main.Application.Observability.MainMetrics>();
        services.AddScoped<ListingStatePublisher>();
        services.AddScoped<IListingStatePass>(p => p.GetRequiredService<ListingStatePublisher>());
        services.AddOptions<Main.Infrastructure.Erasure.ErasureOptions>().Configure(o => o.RetryBackoff = [TimeSpan.FromMinutes(1)]);
        using var provider = services.BuildServiceProvider();
        var dispatcher = new ListingStateDispatcher(provider.GetRequiredService<IServiceScopeFactory>(), new FakeLogger<ListingStateDispatcher>(), TimeProvider.System, provider.GetRequiredService<Microsoft.Extensions.Options.IOptions<Main.Infrastructure.Erasure.ErasureOptions>>());

        await dispatcher.StartAsync(Ct);
        await WaitUntilAsync(() => Volatile.Read(ref publisherRuns) >= 1);
        var afterStartup = Volatile.Read(ref publisherRuns);
        dispatcher.Notify();
        await WaitUntilAsync(() => Volatile.Read(ref publisherRuns) > afterStartup);
        await dispatcher.StopAsync(Ct);

        afterStartup.ShouldBe(1);
        Volatile.Read(ref publisherRuns).ShouldBe(2);
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!condition() && DateTime.UtcNow < deadline)
        {
            await Task.Delay(10, Ct);
        }

        condition().ShouldBeTrue();
    }
}
