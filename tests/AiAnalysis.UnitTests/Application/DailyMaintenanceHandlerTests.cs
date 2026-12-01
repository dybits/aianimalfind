using AiAnalysis.Application.Abstractions;
using AiAnalysis.Application.Maintenance;
using AiAnalysis.Application.Reconcile;
using AiAnalysis.Domain;
using AiAnalysis.UnitTests.TestSupport;
using AIAnimalFind.Contracts.Ai;
using Microsoft.Extensions.Logging.Testing;
using Moq;

namespace AiAnalysis.UnitTests.Application;

/// <summary>The daily run (02-architecture 7.5): the database is touched only when something is due; purge, resume and dead-letter replay.</summary>
public sealed class DailyMaintenanceHandlerTests : IDisposable
{
    private readonly ChainHarness _h;
    private readonly Mock<IMaintenanceMarker> _marker = new();
    private readonly Mock<IDeadLetterReader> _letters = new();
    private readonly Mock<IErasureTombstoneLister> _tombstones = new();
    private readonly Mock<IListingStateReader> _reader = new();
    private readonly Mock<IAiResultsWriter> _results = new();
    private readonly Mock<IAiRepository> _strictRepository = new(MockBehavior.Strict);
    private readonly FakeLogger<DailyMaintenanceHandler> _logger = new();
    private DateTimeOffset? _due;

    public DailyMaintenanceHandlerTests()
        : this(new ChainHarness())
    {
    }

    private DailyMaintenanceHandlerTests(ChainHarness harness)
    {
        _h = harness;
        _marker.Setup(m => m.GetNextDueAsync(It.IsAny<CancellationToken>())).Returns(() => Task.FromResult(_due));
        _marker.Setup(m => m.SetNextDueAsync(It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).Callback<DateTimeOffset, CancellationToken>((due, _) => _due = due).Returns(Task.CompletedTask);
        _marker.Setup(m => m.ReplaceAsync(It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).Callback<DateTimeOffset, CancellationToken>((due, _) => _due = due).Returns(Task.CompletedTask);
        _marker.Setup(m => m.ClearAsync(It.IsAny<CancellationToken>())).Callback(() => _due = null).Returns(Task.CompletedTask);
        _letters.Setup(l => l.ListAsync(It.IsAny<CancellationToken>())).ReturnsAsync([]);
        _tombstones.Setup(t => t.ListAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new ErasureTombstoneList([], false));
        _results.Setup(r => r.DeleteResultsAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
    }

    public void Dispose() => _h.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private ReconcileListingHandler Reconcile(IAiRepository repository, IUnitOfWork unitOfWork, ChainHarness harness) =>
        new(_reader.Object, repository, unitOfWork, _results.Object, _marker.Object, _h.Runner, _h.MatchRepo, _h.Projector, harness.EraserFor(_results.Object), _h.ErasureGuard, new FakeLogger<ReconcileListingHandler>());

    private DailyMaintenanceHandler Handler(IAiRepository? repository = null, ChainHarness? configured = null)
    {
        var harness = configured ?? _h;
        repository ??= _h.Repo;
        return new DailyMaintenanceHandler(_marker.Object, _letters.Object, _tombstones.Object, repository, Reconcile(repository, _h.Repo, harness), harness.Runner, harness.Availability, harness.Metrics, harness.Time, _logger);
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-7/S7")]
    public async Task Run_NoMarkerAndNoDeadLetters_NeverOpensTheDatabase()
    {
        await Handler(_strictRepository.Object).RunAsync(Ct);

        _strictRepository.VerifyNoOtherCalls();
        _logger.Collector.GetSnapshot().ShouldContain(record => record.Id.Id == 9120);
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-7/S7")]
    public async Task Run_MarkerInTheFuture_NeverOpensTheDatabase()
    {
        _due = ChainHarness.Now.AddHours(5);

        await Handler(_strictRepository.Object).RunAsync(Ct);

        _strictRepository.VerifyNoOtherCalls();
        _marker.Verify(m => m.ClearAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-5/S3")]
    public async Task Run_AiSwitchedOffAndMarkerDue_StillPurgesExpiredListings_ButMakesNoModelCall()
    {
        using var off = new ChainHarness(keyPresent: false);
        var expired = Seed(off.Repo, Guid.Parse("cccccccc-0000-0000-0000-000000000003"), ChainHarness.Now.AddDays(-40));
        expired.ApplyState(2, AiListingStatus.Closed, ChainHarness.Now.AddDays(-31), expired.ListingType, expired.Species, expired.OccurredOn, expired.Location, expired.AuthorRef);
        var waiting = Seed(off.Repo, Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001"), ChainHarness.Now.AddHours(-30));
        _due = ChainHarness.Now.AddHours(-1);

        await Handler(off.Repo, off).RunAsync(Ct);

        off.Repo.Listings.ContainsKey(expired.ListingId).ShouldBeFalse();
        off.Repo.Listings.ContainsKey(waiting.ListingId).ShouldBeTrue();
        off.Calls.ShouldBe(0);
        waiting.Photos.Single().State.ShouldBe(PhotoState.Deferred);
        _results.Verify(r => r.DeleteResultsAsync(expired.ListingId, It.IsAny<CancellationToken>()), Times.Once);
        _due.ShouldNotBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-7/S7")]
    public async Task Run_ResumesAListingWhoseRunNeverFinished_ButNotWhileAnotherInvocationHoldsTheLease()
    {
        var crashed = Seed(_h.Repo, Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001"), ChainHarness.Now.AddHours(-30), requested: 2);
        crashed.Photos.Single().MarkAnalysed(ChainHarness.Now.AddHours(-29));
        _h.Repo.HoldLease(crashed.ListingId, ChainHarness.Now.AddMinutes(-3));
        var running = Seed(_h.Repo, Guid.Parse("bbbbbbbb-0000-0000-0000-000000000002"), ChainHarness.Now.AddHours(-20), requested: 2);
        running.Photos.Single().MarkAnalysed(ChainHarness.Now.AddHours(-19));
        _h.Repo.HoldLease(running.ListingId, ChainHarness.Now.AddMinutes(4));
        _due = ChainHarness.Now.AddHours(-1);

        await Handler().RunAsync(Ct);

        _h.Calls.ShouldBe(1);
        _h.Repo.Processed.ShouldContainKey(crashed.ListingId);
        _h.Repo.Processed.ShouldNotContainKey(running.ListingId);
    }

    private static AiListing Seed(FakeAiRepository repository, Guid id, DateTimeOffset since, long requested = 1)
    {
        var listing = AiListing.Create(id);
        listing.ApplyState(1, AiListingStatus.Active, since.AddDays(-1), ListingKind.Found, SpeciesKind.Cat, new DateOnly(2026, 10, 1), new GeoPoint(54, 25), new byte[32]);
        listing.SyncPhotos([(Guid.NewGuid(), 0)]);
        listing.EnsureWork();
        listing.Photos.Single().Defer(since);
        repository.Seed(listing, requested);
        return listing;
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-7/S7")]
    public async Task Run_ResumesDeferredPhotos_OldestFirst_AndWritesTheNextDueDate()
    {
        var older = SeedDeferred(Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001"), ChainHarness.Now.AddHours(-30));
        var newer = SeedDeferred(Guid.Parse("bbbbbbbb-0000-0000-0000-000000000002"), ChainHarness.Now.AddHours(-2));
        var order = new List<Guid>();
        _h.Photos.Setup(p => p.ReadAsync(It.IsAny<string>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .Callback<string, int, CancellationToken>((name, _, _) => order.Add(name.Contains(older.ListingId.ToString("N"), StringComparison.Ordinal) ? older.ListingId : newer.ListingId))
            .ReturnsAsync([1, 2, 3]);
        _due = ChainHarness.Now.AddHours(-1);

        await Handler().RunAsync(Ct);

        order.ShouldBe([older.ListingId, newer.ListingId]);
        older.Photos.Single().State.ShouldBe(PhotoState.Analysed);
        newer.Photos.Single().State.ShouldBe(PhotoState.Analysed);
        _due.ShouldBeNull();
    }

    private AiListing SeedDeferred(Guid id, DateTimeOffset since)
    {
        var listing = AiListing.Create(id);
        listing.ApplyState(1, AiListingStatus.Active, since.AddDays(-1), ListingKind.Found, SpeciesKind.Cat, new DateOnly(2026, 10, 1), new GeoPoint(54, 25), new byte[32]);
        var photoId = Guid.NewGuid();
        listing.SyncPhotos([(photoId, 0)]);
        listing.EnsureWork();
        listing.Photos.Single().Defer(since);
        _h.Repo.Seed(listing, 1);
        return listing;
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-5/S3")]
    public async Task Run_PurgesListingsWhoseRetentionEnded_AndLeavesTheOthers()
    {
        var expired = SeedDeferred(Guid.Parse("cccccccc-0000-0000-0000-000000000003"), ChainHarness.Now.AddDays(-40));
        expired.ApplyState(2, AiListingStatus.Closed, ChainHarness.Now.AddDays(-31), expired.ListingType, expired.Species, expired.OccurredOn, expired.Location, expired.AuthorRef);
        var recent = SeedDeferred(Guid.Parse("dddddddd-0000-0000-0000-000000000004"), ChainHarness.Now.AddDays(-5));
        recent.ApplyState(2, AiListingStatus.Closed, ChainHarness.Now.AddDays(-2), recent.ListingType, recent.Species, recent.OccurredOn, recent.Location, recent.AuthorRef);
        _due = ChainHarness.Now.AddMinutes(-5);

        await Handler().RunAsync(Ct);

        _h.Repo.Listings.ContainsKey(expired.ListingId).ShouldBeFalse();
        _h.Repo.Listings.ContainsKey(recent.ListingId).ShouldBeTrue();
        _results.Verify(r => r.DeleteResultsAsync(expired.ListingId, It.IsAny<CancellationToken>()), Times.Once);
        _results.Verify(r => r.DeleteResultsAsync(recent.ListingId, It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-5/S6")]
    public async Task Run_ReplaysDeadLetteredDocuments_AndDeletesTheLetter()
    {
        var name = ChainHarness.ListingId.ToString("N") + ".json";
        _letters.Setup(l => l.ListAsync(It.IsAny<CancellationToken>())).ReturnsAsync([new DeadLetter("letter-1", [name, name])]);
        _letters.Setup(l => l.DeleteAsync("letter-1", It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        _reader.Setup(r => r.ReadAsync(name, It.IsAny<CancellationToken>())).ReturnsAsync(new StateDocumentRead(StateReadStatus.Read, new ListingStateV1
        {
            SchemaVersion = 1,
            ListingId = ChainHarness.ListingId,
            Version = 9,
            ChangedAt = ChainHarness.Now,
            Status = "Deleted",
        }));
        _h.SeedListing(1, version: 3);

        await Handler().RunAsync(Ct);

        _h.Repo.Listings.ShouldBeEmpty();
        _reader.Verify(r => r.ReadAsync(name, It.IsAny<CancellationToken>()), Times.Once);
        _letters.Verify(l => l.DeleteAsync("letter-1", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-5/S6")]
    public async Task Run_DeadLetterThatCannotBeReplayed_IsKeptForTheNextRun()
    {
        var name = ChainHarness.ListingId.ToString("N") + ".json";
        _letters.Setup(l => l.ListAsync(It.IsAny<CancellationToken>())).ReturnsAsync([new DeadLetter("letter-1", [name])]);
        _reader.Setup(r => r.ReadAsync(name, It.IsAny<CancellationToken>())).ThrowsAsync(new HttpRequestException("storage down"));

        await Handler().RunAsync(Ct);

        _letters.Verify(l => l.DeleteAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-5/S6")]
    public async Task Run_DeadLetterWithNoStateDocuments_IsDeleted()
    {
        _letters.Setup(l => l.ListAsync(It.IsAny<CancellationToken>())).ReturnsAsync([new DeadLetter("letter-2", [])]);
        _letters.Setup(l => l.DeleteAsync("letter-2", It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);

        await Handler().RunAsync(Ct);

        _letters.Verify(l => l.DeleteAsync("letter-2", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-7/S7")]
    public async Task Run_ProcessingOneListingFails_TheOthersStillRun()
    {
        var first = SeedDeferred(Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001"), ChainHarness.Now.AddHours(-30));
        var second = SeedDeferred(Guid.Parse("bbbbbbbb-0000-0000-0000-000000000002"), ChainHarness.Now.AddHours(-2));
        var calls = 0;
        _h.Embeddings.Setup(e => e.EmbedAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns(() => ++calls == 1 ? Task.FromException<float[]>(new HttpRequestException("down")) : Task.FromResult(new float[ListingEmbedding.Dimensions]));
        _due = ChainHarness.Now.AddHours(-1);

        await Handler().RunAsync(Ct);

        first.Embedding.ShouldBeNull();
        second.Embedding.ShouldNotBeNull();
        _logger.Collector.GetSnapshot().ShouldContain(record => record.Id.Id == 9122);
    }

    [Fact]
    [Trait("AC", "FEAT-016/US-4/S5")]
    public async Task Repository_ListingWithADueContextStep_IsResumable_AndTheNextDueDateIsItsDueTime()
    {
        var listing = AiListing.Create(ChainHarness.ListingId);
        listing.ApplyState(5, AiListingStatus.Active, ChainHarness.Now, ListingKind.Lost, SpeciesKind.Dog, new DateOnly(2026, 10, 19), new GeoPoint(54.7, 25.3), new byte[32]);
        _h.Repo.AddListing(listing);
        _h.Repo.Processed[listing.ListingId] = 5;
        var due = ChainHarness.Now.AddHours(6);
        listing.DeferContext(due);

        (await _h.Repo.GetResumableAsync(due.AddMinutes(-1), Ct)).ShouldBeEmpty();
        (await _h.Repo.GetResumableAsync(due, Ct)).ShouldBe([listing.ListingId]);
        (await _h.Repo.GetNextDueAsync(Ct)).ShouldBe(due);

        listing.ClearContextDue();

        (await _h.Repo.GetResumableAsync(due, Ct)).ShouldBeEmpty();
        (await _h.Repo.GetNextDueAsync(Ct)).ShouldBeNull();
    }
}
