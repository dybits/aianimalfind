using FluentValidation;
using Main.Application.Listings.Close;
using Main.Application.Listings.Delete;
using Main.Application.Listings.Reopen;
using Main.Domain.Listings;
using Main.UnitTests.TestSupport;
using Microsoft.Extensions.Logging.Testing;
using Moq;

namespace Main.UnitTests.Application;

/// <summary>FEAT-017 T7: which changes end a chip match and so refresh the other side (and which never do).</summary>
public sealed class ChipFanOutTriggerTests : IDisposable
{
    private const string Chip = "981020000123456";

    private static readonly Guid _counterpart = Guid.Parse("cccccccc-0000-0000-0000-000000000001");

    private readonly ManageListingFixture _manage = new();
    private readonly ModerationFixture _moderation = new();

    public void Dispose()
    {
        _manage.Dispose();
        _moderation.Dispose();
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private void CounterpartExists()
    {
        _manage.ChipQueries.Setup(q => q.GetFanOutIdsAsync(Chip, It.IsAny<ListingType>(), It.IsAny<Guid>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([_counterpart]);
        _moderation.ChipQueries.Setup(q => q.GetFanOutIdsAsync(Chip, It.IsAny<ListingType>(), It.IsAny<Guid>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([_counterpart]);
    }

    private CloseListingHandler Close() => new(
        new CloseListingValidator(),
        _manage.UnitOfWork.Object,
        _manage.Listings.Object,
        _manage.Lifecycle.Object,
        _manage.Outbox.Object,
        _manage.Signal.Object,
        _manage.FanOut(),
        _manage.Time,
        new FakeLogger<CloseListingHandler>());

    private DeleteListingHandler Delete() => new(
        _manage.UnitOfWork.Object,
        _manage.Listings.Object,
        _manage.Lifecycle.Object,
        _manage.Store.Object,
        _manage.Outbox.Object,
        _manage.Signal.Object,
        _manage.FanOut(),
        _manage.Time,
        new FakeLogger<DeleteListingHandler>());

    private static CloseListingCommand CloseCommand() => new(ListingBuilder.AuthorId, ListingBuilder.ListingId, CloseReason.Reunited);

    private static DeleteListingCommand DeleteCommand() => new(ListingBuilder.AuthorId, ListingBuilder.ListingId);

    [Fact]
    [Trait("AC", "FEAT-017/US-6/S2")]
    public async Task Close_ActiveWithChip_FansOutOnce()
    {
        CounterpartExists();
        _manage.WithTransaction(ManageListingFixture.StoredListing(chip: Chip));

        await Close().HandleAsync(CloseCommand(), Ct);

        _manage.OutboxRows.ShouldBe([ListingBuilder.ListingId, _counterpart]);
        _manage.Bumped.ShouldBe([_counterpart]);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-6/S2")]
    public async Task Close_NoChip_NoFanOut()
    {
        _manage.WithTransaction(ManageListingFixture.StoredListing());

        await Close().HandleAsync(CloseCommand(), Ct);

        _manage.OutboxRows.ShouldBe([ListingBuilder.ListingId]);
        _manage.ChipQueries.Verify(q => q.GetFanOutIdsAsync(It.IsAny<string>(), It.IsAny<ListingType>(), It.IsAny<Guid>(), It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-1/S5")]
    public async Task Close_ChipShorterThanKey_NoFanOut()
    {
        _manage.WithTransaction(ManageListingFixture.StoredListing(chip: "12345678"));

        await Close().HandleAsync(CloseCommand(), Ct);

        _manage.ChipQueries.Verify(q => q.GetFanOutIdsAsync(It.IsAny<string>(), It.IsAny<ListingType>(), It.IsAny<Guid>(), It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Never);
        _manage.Bumped.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-11/S1")]
    public async Task Delete_ActiveWithChip_FansOutWithTheKeyBeforeErasure()
    {
        CounterpartExists();
        var stored = ManageListingFixture.StoredListing(chip: Chip);
        _manage.WithTransaction(stored).WithDeletes();

        await Delete().HandleAsync(DeleteCommand(), Ct);

        stored.ChipNumber.ShouldBeNull();
        _manage.ChipQueries.Verify(q => q.GetFanOutIdsAsync(Chip, ListingType.Lost, ListingBuilder.AuthorId, 21, It.IsAny<CancellationToken>()), Times.Once);
        _manage.Bumped.ShouldBe([_counterpart]);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-11/S1")]
    public async Task Delete_AlreadyClosed_NoFanOut()
    {
        CounterpartExists();
        var stored = ManageListingFixture.StoredListing(chip: Chip);
        stored.Close(CloseReason.Reunited, ListingBuilder.Now);
        _manage.WithTransaction(stored).WithDeletes();

        await Delete().HandleAsync(DeleteCommand(), Ct);

        _manage.Bumped.ShouldBeEmpty();
        _manage.OutboxRows.ShouldBe([ListingBuilder.ListingId]);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-6/S3")]
    public async Task Remove_Active_FansOut()
    {
        CounterpartExists();
        var listing = ModerationFixture.StoredListing();
        typeof(Listing).GetProperty(nameof(Listing.ChipNumber))!.SetValue(listing, Chip);
        _moderation.WithStored(listing).WithStaffView(listing);

        await _moderation.Remove().HandleAsync(ModerationFixture.Command(), Ct);

        _moderation.AiSignals.Verify(s => s.BumpAsync(_counterpart, It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Once);
        _moderation.OutboxRows.ShouldContain(_counterpart);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-6/S3")]
    public async Task Remove_Closed_NoFanOut()
    {
        CounterpartExists();
        var listing = ModerationFixture.StoredListing(ListingStatus.Closed);
        typeof(Listing).GetProperty(nameof(Listing.ChipNumber))!.SetValue(listing, Chip);
        _moderation.WithStored(listing).WithStaffView(listing);

        await _moderation.Remove().HandleAsync(ModerationFixture.Command(), Ct);

        _moderation.AiSignals.Verify(s => s.BumpAsync(It.IsAny<Guid>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-6/S4")]
    public async Task Restore_NoFanOut()
    {
        CounterpartExists();
        var listing = ModerationFixture.StoredListing(ListingStatus.Removed);
        typeof(Listing).GetProperty(nameof(Listing.ChipNumber))!.SetValue(listing, Chip);
        _moderation.WithStored(listing).WithStaffView(listing);

        await _moderation.Restore().HandleAsync(ModerationFixture.Command("Reviewed, content is fine"), Ct);

        _moderation.AiSignals.Verify(s => s.BumpAsync(It.IsAny<Guid>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-6/S4")]
    public async Task Reopen_NoFanOut()
    {
        CounterpartExists();
        var stored = ManageListingFixture.StoredListing(chip: Chip);
        stored.Close(CloseReason.Reunited, ListingBuilder.Now);
        _manage.WithTransaction(stored);
        _manage.Quota.Setup(q => q.GetAsync(ListingBuilder.AuthorId, It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).ReturnsAsync(new Main.Application.Abstractions.ListingQuota(0, null, 0));
        var handler = new ReopenListingHandler(
            _manage.UnitOfWork.Object,
            _manage.Listings.Object,
            _manage.Quota.Object,
            _manage.Outbox.Object,
            _manage.Signal.Object,
            _manage.Time,
            Microsoft.Extensions.Options.Options.Create(_manage.Options),
            new FakeLogger<ReopenListingHandler>());

        await handler.HandleAsync(new ReopenListingCommand(ListingBuilder.AuthorId, ListingBuilder.ListingId), Ct);

        _manage.Bumped.ShouldBeEmpty();
        _manage.OutboxRows.ShouldBe([ListingBuilder.ListingId]);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-3/S3")]
    public async Task Edit_ChipChanged_FansOutForOldKeyOnly()
    {
        CounterpartExists();
        var stored = ManageListingFixture.StoredListing(ListingType.Lost, photos: 0, chip: Chip);
        _manage.WithRow(stored).WithTransaction(stored).WithChecksPassing();

        await _manage.EditHandler().HandleAsync(ManageListingFixture.Edit(chip: "981020000999999", type: ListingType.Lost), Ct);

        _manage.ChipQueries.Verify(q => q.GetFanOutIdsAsync(Chip, ListingType.Found, ListingBuilder.AuthorId, 21, It.IsAny<CancellationToken>()), Times.Once);
        _manage.ChipQueries.Verify(q => q.GetFanOutIdsAsync("981020000999999", It.IsAny<ListingType>(), It.IsAny<Guid>(), It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Never);
        _manage.Bumped.ShouldBe([_counterpart]);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-3/S4")]
    public async Task Edit_ChipCleared_FansOutForOldKey()
    {
        CounterpartExists();
        var stored = ManageListingFixture.StoredListing(ListingType.Lost, photos: 0, chip: Chip);
        _manage.WithRow(stored).WithTransaction(stored).WithChecksPassing();

        await _manage.EditHandler().HandleAsync(ManageListingFixture.Edit(chip: null, type: ListingType.Lost), Ct);

        _manage.Bumped.ShouldBe([_counterpart]);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-3/S2")]
    public async Task Edit_ChipUnchanged_NoFanOut()
    {
        CounterpartExists();
        var stored = ManageListingFixture.StoredListing(ListingType.Lost, photos: 0, chip: Chip);
        _manage.WithRow(stored).WithTransaction(stored).WithChecksPassing();

        await _manage.EditHandler().HandleAsync(ManageListingFixture.Edit(chip: "981 020 000 123 456", type: ListingType.Lost), Ct);

        _manage.Bumped.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-6/S2")]
    public async Task FanOut_IsInsideTheTransactionBeforeSave()
    {
        CounterpartExists();
        var journal = new List<string>();
        _manage.WithTransaction(ManageListingFixture.StoredListing(chip: Chip));
        _manage.UnitOfWork.Setup(u => u.RunAsync(It.IsAny<Func<CancellationToken, Task<bool>>>(), It.IsAny<CancellationToken>()))
            .Returns<Func<CancellationToken, Task<bool>>, CancellationToken>(async (operation, token) =>
            {
                journal.Add("begin");
                await operation(token);
                journal.Add("end");
            });
        _manage.UnitOfWork.Setup(u => u.SaveChangesAsync(It.IsAny<CancellationToken>())).Returns(() =>
        {
            journal.Add("save");
            return Task.CompletedTask;
        });
        _manage.AiSignals.Setup(s => s.BumpAsync(It.IsAny<Guid>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                journal.Add("bump");
                return Task.CompletedTask;
            });

        await Close().HandleAsync(CloseCommand(), Ct);

        journal.ShouldBe(["begin", "bump", "save", "end"]);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-6/S2")]
    public async Task FanOut_RetriedOperation_DoesNotDoubleCount()
    {
        CounterpartExists();
        _manage.WithTransaction(null);
        _manage.Listings.Setup(l => l.GetForUpdateAsync(ListingBuilder.ListingId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => ManageListingFixture.StoredListing(chip: Chip));
        var attempt = 0;
        _manage.UnitOfWork.Setup(u => u.RunAsync(It.IsAny<Func<CancellationToken, Task<bool>>>(), It.IsAny<CancellationToken>()))
            .Returns<Func<CancellationToken, Task<bool>>, CancellationToken>(async (operation, token) =>
            {
                // The first attempt is rolled back (its writes are discarded), the second is the one that commits.
                attempt++;
                await operation(token);
                _manage.Bumped.Clear();
                _manage.OutboxRows.Clear();
                attempt++;
                await operation(token);
            });

        await Close().HandleAsync(CloseCommand(), Ct);

        attempt.ShouldBe(2);
        _manage.Bumped.ShouldBe([_counterpart]);
        _manage.OutboxRows.Count(id => id == _counterpart).ShouldBe(1);
    }
}
