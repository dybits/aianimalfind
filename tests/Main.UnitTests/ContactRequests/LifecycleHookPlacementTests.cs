using Main.Application.Abstractions;
using Main.Application.ContactRequests;
using Main.Application.Listings.Close;
using Main.Application.Listings.Delete;
using Main.Application.Listings.Reopen;
using Main.Application.Results;
using Main.Domain.Listings;
using Main.UnitTests.TestSupport;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using Moq;

namespace Main.UnitTests.ContactRequests;

/// <summary>
/// Where the cancellation hook is called (FEAT-011 T16): once, inside the same unit of work and before its save, only when the listing really
/// left Active - and never on reopen. Asserted per handler, so a forgotten path of a future handler is visible in review.
/// </summary>
public sealed class LifecycleHookPlacementTests : IDisposable
{
    private readonly ManageListingFixture _manage = new();
    private readonly ModerationFixture _moderation = new();

    public LifecycleHookPlacementTests()
    {
        _manage.Lifecycle
            .Setup(l => l.OnListingLeftActiveAsync(It.IsAny<Guid>(), It.IsAny<DateTimeOffset>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .Returns<Guid, DateTimeOffset, bool, CancellationToken>((id, _, _, _) =>
            {
                _manage.Journal.Add("lifecycle");
                return Task.FromResult(new ContactLifecycleOutcome(id, 1, 0, 0, 1));
            });
        _manage.Lifecycle.Setup(l => l.Committed(It.IsAny<ContactLifecycleOutcome>())).Callback(() => _manage.Journal.Add("committed"));

        _moderation.Lifecycle
            .Setup(l => l.OnListingLeftActiveAsync(It.IsAny<Guid>(), It.IsAny<DateTimeOffset>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .Returns<Guid, DateTimeOffset, bool, CancellationToken>((id, _, _, _) =>
            {
                _moderation.Journal.Add("lifecycle");
                return Task.FromResult(new ContactLifecycleOutcome(id, 1, 0, 0, 1));
            });
        _moderation.Lifecycle.Setup(l => l.Committed(It.IsAny<ContactLifecycleOutcome>())).Callback(() => _moderation.Journal.Add("committed"));
    }

    public void Dispose()
    {
        _manage.Dispose();
        _moderation.Dispose();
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

    private ReopenListingHandler Reopen() => new(
        _manage.UnitOfWork.Object,
        _manage.Listings.Object,
        _manage.Quota.Object,
        _manage.Outbox.Object,
        _manage.Signal.Object,
        _manage.Time,
        Options.Create(_manage.Options),
        new FakeLogger<ReopenListingHandler>());

    private static CloseListingCommand CloseCommand() => new(ListingBuilder.AuthorId, ListingBuilder.ListingId, CloseReason.Reunited);

    // ---- close ----

    [Fact]
    [Trait("AC", "FEAT-011/BR-6")]
    public async Task Close_CallsTheHookOnce_BeforeTheSave_AndReportsTheCommitAfterIt()
    {
        _manage.WithTransaction(ManageListingFixture.StoredListing());

        var result = await Close().HandleAsync(CloseCommand(), TestContext.Current.CancellationToken);

        result.Status.ShouldBe(ResultStatus.Ok);
        _manage.Journal.ShouldBe(["lifecycle", "save", "committed"]);
        _manage.Lifecycle.Verify(l => l.OnListingLeftActiveAsync(ListingBuilder.ListingId, ListingBuilder.Now, false, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-011/BR-6")]
    public async Task Close_OfSomeoneElsesOrAnAlreadyClosedListing_DoesNotCallTheHook()
    {
        var closed = ManageListingFixture.StoredListing();
        closed.Close(CloseReason.Reunited, ListingBuilder.Now);
        _manage.WithTransaction(closed);
        (await Close().HandleAsync(CloseCommand(), TestContext.Current.CancellationToken)).Status.ShouldBe(ResultStatus.Conflict);

        _manage.Listings.Setup(l => l.GetForUpdateAsync(ListingBuilder.ListingId, It.IsAny<CancellationToken>())).ReturnsAsync((Listing?)null);
        (await Close().HandleAsync(CloseCommand(), TestContext.Current.CancellationToken)).Status.ShouldBe(ResultStatus.NotFound);

        _manage.Lifecycle.Verify(l => l.OnListingLeftActiveAsync(It.IsAny<Guid>(), It.IsAny<DateTimeOffset>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
        _manage.Lifecycle.Verify(l => l.Committed(It.IsAny<ContactLifecycleOutcome>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-011/BR-6")]
    public async Task Close_WhenTheSaveFails_NeverReportsACommit()
    {
        _manage.WithTransaction(ManageListingFixture.StoredListing(), saveFailure: new ListingConcurrencyException());

        var result = await Close().HandleAsync(CloseCommand(), TestContext.Current.CancellationToken);

        result.Status.ShouldBe(ResultStatus.Conflict);
        _manage.Lifecycle.Verify(l => l.Committed(It.IsAny<ContactLifecycleOutcome>()), Times.Never);
    }

    // ---- delete ----

    [Fact]
    [Trait("AC", "FEAT-011/BR-8")]
    public async Task Delete_CallsTheHookOnceWithOwnerDeleted_BeforeTheSave_AndReportsTheCommit()
    {
        var stored = ManageListingFixture.StoredListing(photos: 1);
        _manage.WithTransaction(stored).WithDeletes();

        var result = await Delete().HandleAsync(new DeleteListingCommand(ListingBuilder.AuthorId, ListingBuilder.ListingId), TestContext.Current.CancellationToken);

        result.Status.ShouldBe(ResultStatus.Ok);
        _manage.Journal.Take(3).ShouldBe(["lifecycle", "save", "committed"]);
        _manage.Lifecycle.Verify(l => l.OnListingLeftActiveAsync(ListingBuilder.ListingId, ListingBuilder.Now, true, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-011/BR-8")]
    public async Task Delete_OfAnAlreadyDeletedOrForeignListing_DoesNotCallTheHook()
    {
        var deleted = ManageListingFixture.StoredListing(photos: 1);
        deleted.Delete(ListingBuilder.Now);
        _manage.WithTransaction(deleted).WithDeletes();

        (await Delete().HandleAsync(new DeleteListingCommand(ListingBuilder.AuthorId, ListingBuilder.ListingId), TestContext.Current.CancellationToken))
            .Status.ShouldBe(ResultStatus.NotFound);

        _manage.Lifecycle.Verify(l => l.OnListingLeftActiveAsync(It.IsAny<Guid>(), It.IsAny<DateTimeOffset>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    // ---- reopen ----

    [Fact]
    [Trait("AC", "FEAT-011/BR-6")]
    public async Task Reopen_NeverCallsTheHook_ARequestIsNeverRevived()
    {
        var closed = ManageListingFixture.StoredListing();
        closed.Close(CloseReason.Reunited, ListingBuilder.Now);
        _manage.WithTransaction(closed);
        _manage.Quota.Setup(q => q.GetAsync(ListingBuilder.AuthorId, It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ListingQuota(0, null, 0));

        var result = await Reopen().HandleAsync(new ReopenListingCommand(ListingBuilder.AuthorId, ListingBuilder.ListingId), TestContext.Current.CancellationToken);

        result.Status.ShouldBe(ResultStatus.Ok);
        _manage.Lifecycle.VerifyNoOtherCalls();
    }

    // ---- moderator remove / restore / dismiss ----

    [Fact]
    [Trait("AC", "FEAT-011/US-2")]
    public async Task Remove_CallsTheHookOnce_BeforeTheSave_AndReportsTheCommit()
    {
        _moderation.WithStored(ModerationFixture.StoredListing(ListingStatus.Active), [ModerationFixture.OpenReport()]);
        _moderation.WithStaffView(ModerationFixture.StoredListing(ListingStatus.Removed));

        var result = await _moderation.Remove().HandleAsync(ModerationFixture.Command(), TestContext.Current.CancellationToken);

        result.Status.ShouldBe(ResultStatus.Ok);
        _moderation.Journal.ShouldBe(["lifecycle", "save", "committed"]);
        _moderation.Lifecycle.Verify(l => l.OnListingLeftActiveAsync(ListingBuilder.ListingId, ListingBuilder.Now, false, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-2")]
    public async Task Remove_OfAnAlreadyRemovedListing_DoesNotCallTheHook()
    {
        _moderation.WithStored(ModerationFixture.StoredListing(ListingStatus.Removed), []);

        var result = await _moderation.Remove().HandleAsync(ModerationFixture.Command(), TestContext.Current.CancellationToken);

        result.Status.ShouldBe(ResultStatus.Conflict);
        _moderation.Lifecycle.Verify(l => l.OnListingLeftActiveAsync(It.IsAny<Guid>(), It.IsAny<DateTimeOffset>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
        _moderation.Lifecycle.Verify(l => l.Committed(It.IsAny<ContactLifecycleOutcome>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-2")]
    public async Task Restore_NeverCallsTheHook_ARemovedListingDoesNotRevivePastRequests()
    {
        var removed = ModerationFixture.StoredListing(ListingStatus.Removed);
        _moderation.WithStored(removed, []);
        _moderation.WithStaffView(removed);

        await _moderation.Restore().HandleAsync(ModerationFixture.Command(), TestContext.Current.CancellationToken);

        _moderation.Lifecycle.Verify(l => l.OnListingLeftActiveAsync(It.IsAny<Guid>(), It.IsAny<DateTimeOffset>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
    }
}
