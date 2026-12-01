using AiAnalysis.Application.Abstractions;
using AiAnalysis.Application.Reconcile;
using AiAnalysis.Domain;
using AiAnalysis.UnitTests.TestSupport;
using AIAnimalFind.Contracts.Ai;
using Microsoft.Extensions.Logging.Testing;
using Moq;

namespace AiAnalysis.UnitTests.Application;

/// <summary>The trigger handler (02-architecture 7.1): validation, version rules, status transitions, tombstones, photo diff.</summary>
public sealed class ReconcileListingHandlerTests : IDisposable
{
    private static readonly string _name = ChainHarness.ListingId.ToString("N") + ".json";

    private readonly ChainHarness _h = new();
    private readonly Mock<IListingStateReader> _reader = new();
    private readonly Mock<IAiResultsWriter> _results = new();
    private readonly Mock<IMaintenanceMarker> _marker = new();
    private readonly FakeLogger<ReconcileListingHandler> _logger = new();

    public ReconcileListingHandlerTests()
    {
        _results.Setup(r => r.DeleteResultsAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        _marker.Setup(m => m.SetNextDueAsync(It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
    }

    public void Dispose() => _h.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private ReconcileListingHandler Handler() => new(_reader.Object, _h.Repo, _h.Repo, _results.Object, _marker.Object, _h.Runner, _h.MatchRepo, _h.Projector, _h.EraserFor(_results.Object), _h.ErasureGuard, _logger);

    private static ListingStateV1 Document(
        long version = 5,
        string status = "Active",
        int photos = 2,
        DateTimeOffset? since = null,
        string listingType = "Lost") => new()
        {
            SchemaVersion = 1,
            ListingId = ChainHarness.ListingId,
            Version = version,
            ChangedAt = ChainHarness.Now,
            Status = status,
            StatusSince = since ?? ChainHarness.Now,
            ListingType = listingType,
            Species = "Dog",
            OccurredOn = new DateOnly(2026, 10, 19),
            PublicLocation = new ListingStatePointV1(54.7, 25.3),
            AuthorRef = new string('a', 64),
            Photos = [.. Enumerable.Range(1, photos).Select(number => new ListingStatePhotoV1(ChainHarness.PhotoId(number), number - 1, StateDocumentRules.PhotoBlobName(ChainHarness.ListingId, ChainHarness.PhotoId(number))))],
        };

    private static ListingStateV1 Tombstone(long version) => new()
    {
        SchemaVersion = 1,
        ListingId = ChainHarness.ListingId,
        Version = version,
        ChangedAt = ChainHarness.Now,
        Status = "Deleted",
    };

    private void Serve(ListingStateV1 document) =>
        _reader.Setup(r => r.ReadAsync(_name, It.IsAny<CancellationToken>())).ReturnsAsync(new StateDocumentRead(StateReadStatus.Read, document));

    // ---- invalid input: logged and ignored, success ----

    [Theory]
    [InlineData("listing.json")]
    [InlineData("../secret.json")]
    [InlineData("AAAAAAAABBBBBBBBCCCCCCCCDDDDDDDD.json")]
    [InlineData("11111111111111111111111111111111.txt")]
    [InlineData("")]
    [Trait("AC", "FEAT-007/US-5/S5")]
    public async Task Handle_NameThatIsNotAStateDocument_IsIgnoredWithoutReadingAnything(string name)
    {
        await Handler().HandleAsync(name, Ct);

        _reader.VerifyNoOtherCalls();
        _logger.Collector.GetSnapshot().ShouldContain(record => record.Id.Id == 9101);
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-5/S5")]
    public async Task Handle_UnreadableOrMissingDocument_IsIgnored()
    {
        _reader.Setup(r => r.ReadAsync(_name, It.IsAny<CancellationToken>())).ReturnsAsync(new StateDocumentRead(StateReadStatus.Invalid, null));

        await Handler().HandleAsync(_name, Ct);

        _h.Repo.Listings.ShouldBeEmpty();
        _h.Calls.ShouldBe(0);
    }

    private static ListingStateV1 Corrupt(string label)
    {
        var d = Document();
        return label switch
        {
            "schema" => d with { SchemaVersion = 2 },
            "id" => d with { ListingId = Guid.NewGuid() },
            "status" => d with { Status = "Archived" },
            "type" => d with { ListingType = "Sighting" },
            "species" => d with { Species = "Dragon" },
            "latitude" => d with { PublicLocation = new ListingStatePointV1(91, 25) },
            "longitude" => d with { PublicLocation = new ListingStatePointV1(54, 181) },
            "author" => d with { AuthorRef = "short" },
            "toomany" => d with { Photos = [.. Document(photos: 5).Photos!, new ListingStatePhotoV1(Guid.NewGuid(), 4, "x")] },
            "blobname" => d with { Photos = [new ListingStatePhotoV1(ChainHarness.PhotoId(1), 0, "listings/other/path/full.jpg")] },
            "url" => d with { Photos = [new ListingStatePhotoV1(ChainHarness.PhotoId(1), 0, "https://evil.example/full.jpg")] },
            "duplicate" => d with { Photos = [d.Photos![0], d.Photos[0]] },
            "missing" => d with { PublicLocation = null },
            _ => throw new ArgumentOutOfRangeException(nameof(label)),
        };
    }

    [Theory]
    [InlineData("schema")]
    [InlineData("id")]
    [InlineData("status")]
    [InlineData("type")]
    [InlineData("species")]
    [InlineData("latitude")]
    [InlineData("longitude")]
    [InlineData("author")]
    [InlineData("toomany")]
    [InlineData("blobname")]
    [InlineData("url")]
    [InlineData("duplicate")]
    [InlineData("missing")]
    [Trait("AC", "FEAT-007/US-5/S5")]
    public async Task Handle_InvalidDocument_IsLoggedAndIgnoredWithSuccess(string label)
    {
        Serve(Corrupt(label));

        await Handler().HandleAsync(_name, Ct);

        _h.Repo.Listings.ShouldBeEmpty();
        _h.Calls.ShouldBe(0);
        _logger.Collector.GetSnapshot().ShouldContain(record => record.Id.Id == 9101);
    }

    // ---- active listings ----

    [Fact]
    [Trait("AC", "FEAT-007/US-1/S1")]
    public async Task Handle_NewActiveListing_IsStoredAndTheChainRuns()
    {
        Serve(Document(version: 5, photos: 2));

        await Handler().HandleAsync(_name, Ct);

        var listing = _h.Repo.Listings[ChainHarness.ListingId];
        listing.Status.ShouldBe(AiListingStatus.Active);
        listing.SourceVersion.ShouldBe(5);
        listing.ListingType.ShouldBe(ListingKind.Lost);
        listing.Species.ShouldBe(SpeciesKind.Dog);
        listing.Location.ShouldBe(new GeoPoint(54.7, 25.3));
        listing.AuthorRef.Length.ShouldBe(32);
        listing.Photos.Count.ShouldBe(2);
        listing.PurgeAfter.ShouldBeNull();
        _h.Calls.ShouldBe(2);
        _h.Repo.Processed[ChainHarness.ListingId].ShouldBe(5);
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-1/S8")]
    public async Task Handle_SameOrOlderVersion_DoesNothing()
    {
        Serve(Document(version: 5));
        await Handler().HandleAsync(_name, Ct);
        var calls = _h.Calls;

        await Handler().HandleAsync(_name, Ct);
        Serve(Document(version: 3, photos: 1));
        await Handler().HandleAsync(_name, Ct);

        _h.Calls.ShouldBe(calls);
        _h.Repo.Listings[ChainHarness.ListingId].Photos.Count.ShouldBe(2);
        _logger.Collector.GetSnapshot().Count(record => record.Id.Id == 9102).ShouldBe(2);
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-4/S1")]
    public async Task Handle_NewerVersionWithARemovedPhoto_RemovesItsRowsAndRebuilds()
    {
        Serve(Document(version: 5, photos: 3));
        await Handler().HandleAsync(_name, Ct);
        var stepsBefore = _h.Repo.Steps.Count;

        Serve(Document(version: 6, photos: 2));
        await Handler().HandleAsync(_name, Ct);

        _h.Repo.Listings[ChainHarness.ListingId].Photos.Select(photo => photo.PhotoId).ShouldBe([ChainHarness.PhotoId(1), ChainHarness.PhotoId(2)]);
        stepsBefore.ShouldBe(3);
        _h.Repo.Steps.Count.ShouldBe(2);
        _h.Repo.Steps.ShouldNotContain(step => step.PhotoId == ChainHarness.PhotoId(3));
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-5/S1")]
    public async Task Handle_ActiveListingWithoutPhotos_StoresItAndShowsPending()
    {
        Serve(Document(photos: 0));

        await Handler().HandleAsync(_name, Ct);

        _h.Calls.ShouldBe(0);
        _h.Written.Single().AnalysisState.ShouldBe("Pending");
    }

    // ---- status changes ----

    [Theory]
    [InlineData("Closed")]
    [InlineData("Removed")]
    [Trait("AC", "FEAT-007/US-5/S3")]
    public async Task Handle_ClosedOrRemoved_IsHiddenKeepsTheDataForThirtyDaysAndSchedulesThePurge(string status)
    {
        Serve(Document(version: 5));
        await Handler().HandleAsync(_name, Ct);
        var since = ChainHarness.Now.AddHours(2);

        Serve(Document(version: 6, status: status, since: since));
        await Handler().HandleAsync(_name, Ct);

        var listing = _h.Repo.Listings[ChainHarness.ListingId];
        listing.Status.ShouldBe(Enum.Parse<AiListingStatus>(status));
        listing.PurgeAfter.ShouldBe(since.AddDays(30));
        listing.Traits.ShouldNotBeNull();
        _results.Verify(r => r.DeleteResultsAsync(ChainHarness.ListingId, It.IsAny<CancellationToken>()), Times.Once);
        _marker.Verify(m => m.SetNextDueAsync(since.AddDays(30), It.IsAny<CancellationToken>()), Times.Once);
        _h.Calls.ShouldBe(2);
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-5/S4")]
    public async Task Handle_ReopenedWithinThirtyDays_ReusesEverythingWithNoModelCall()
    {
        Serve(Document(version: 5));
        await Handler().HandleAsync(_name, Ct);
        Serve(Document(version: 6, status: "Closed", since: ChainHarness.Now.AddHours(1)));
        await Handler().HandleAsync(_name, Ct);
        var calls = _h.Calls;
        var embeddings = _h.EmbeddedTexts.Count;

        Serve(Document(version: 7));
        await Handler().HandleAsync(_name, Ct);

        _h.Calls.ShouldBe(calls);
        _h.EmbeddedTexts.Count.ShouldBe(embeddings);
        var listing = _h.Repo.Listings[ChainHarness.ListingId];
        listing.Status.ShouldBe(AiListingStatus.Active);
        listing.PurgeAfter.ShouldBeNull();
        _h.Written.Last().AnalysisState.ShouldBe("Analysed");
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-5/S3")]
    public async Task Handle_ClosedListingNeverSeenBefore_IsRecordedSoAnOlderDocumentCannotRevertIt()
    {
        Serve(Document(version: 6, status: "Closed"));
        await Handler().HandleAsync(_name, Ct);

        Serve(Document(version: 5));
        await Handler().HandleAsync(_name, Ct);

        _h.Repo.Listings[ChainHarness.ListingId].Status.ShouldBe(AiListingStatus.Closed);
        _h.Calls.ShouldBe(0);
    }

    // ---- tombstone ----

    [Fact]
    [Trait("AC", "FEAT-007/US-5/S2")]
    public async Task Handle_Tombstone_PurgesEveryRowAndTheResultDocuments()
    {
        Serve(Document(version: 5));
        await Handler().HandleAsync(_name, Ct);

        Serve(Tombstone(6));
        await Handler().HandleAsync(_name, Ct);

        _h.Repo.Listings.ShouldBeEmpty();
        _h.Repo.Steps.ShouldBeEmpty();
        _results.Verify(r => r.DeleteResultsAsync(ChainHarness.ListingId, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-5/S2")]
    public async Task Handle_TombstoneForAListingNeverSeen_EnsuresNothingExistsAndSucceeds()
    {
        Serve(Tombstone(6));

        await Handler().HandleAsync(_name, Ct);

        _h.Repo.Listings.ShouldBeEmpty();
        _results.Verify(r => r.DeleteResultsAsync(ChainHarness.ListingId, It.IsAny<CancellationToken>()), Times.Once);
        _h.Calls.ShouldBe(0);
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-5/S2")]
    public async Task Handle_OutOfOrder_OldActiveDocumentAfterTheTombstone_NothingComesBack()
    {
        Serve(Document(version: 5));
        await Handler().HandleAsync(_name, Ct);
        Serve(Tombstone(6));
        await Handler().HandleAsync(_name, Ct);
        var calls = _h.Calls;

        // The reader always serves the current blob; a late event for the old state reads the tombstone again.
        await Handler().HandleAsync(_name, Ct);

        _h.Repo.Listings.ShouldBeEmpty();
        _h.Calls.ShouldBe(calls);
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-5/S2")]
    public async Task Handle_ListingDeletedAndCreatedAgainWithANewerVersion_IsAnewListingForTheAi()
    {
        Serve(Document(version: 5));
        await Handler().HandleAsync(_name, Ct);
        Serve(Tombstone(6));
        await Handler().HandleAsync(_name, Ct);
        var calls = _h.Calls;

        Serve(Document(version: 7));
        await Handler().HandleAsync(_name, Ct);

        _h.Calls.ShouldBe(calls + 2);
    }

    // ---- lease ----

    [Fact]
    [Trait("AC", "FEAT-007/US-1/S8")]
    public async Task Handle_LeaseHeldByAnotherInvocation_RecordsTheRequestAndReturnsSuccess()
    {
        Serve(Document(version: 5));
        _h.Repo.HoldLease(ChainHarness.ListingId, ChainHarness.Now.AddMinutes(4));

        await Handler().HandleAsync(_name, Ct);

        _h.Calls.ShouldBe(0);
        (await _h.Repo.GetRequestedVersionAsync(ChainHarness.ListingId, Ct)).ShouldBe(5);
    }

    // ---- review fixes: a failed run is retried, a changed photo set gives failed photos a fresh start ----

    [Fact]
    [Trait("AC", "FEAT-007/US-1/S8")]
    public async Task Handle_ChainFailedOnce_TheRedeliveryOfTheSameDocumentFinishesTheWork()
    {
        Serve(Document(version: 5, photos: 2));
        var attempts = 0;
        _h.Embeddings.Setup(e => e.EmbedAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns(() => ++attempts == 1 ? Task.FromException<float[]>(new HttpRequestException("down")) : Task.FromResult(new float[ListingEmbedding.Dimensions]));

        await Should.ThrowAsync<HttpRequestException>(() => Handler().HandleAsync(_name, Ct));
        _h.Repo.Processed.ShouldNotContainKey(ChainHarness.ListingId);

        await Handler().HandleAsync(_name, Ct);

        _h.Repo.Processed[ChainHarness.ListingId].ShouldBe(5);
        _h.Repo.Listings[ChainHarness.ListingId].Embedding.ShouldNotBeNull();
        _h.Written.Last().AnalysisState.ShouldBe("Analysed");
        _h.Calls.ShouldBe(2);
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-1/S8")]
    public async Task Handle_CrashedBeforeTheVersionWasRequested_TheRedeliveryRunsTheChain()
    {
        // The state was saved (SourceVersion 5), but the request of the version never happened: nothing is requested, nothing processed.
        var listing = AiListing.Create(ChainHarness.ListingId);
        listing.ApplyState(5, AiListingStatus.Active, ChainHarness.Now, ListingKind.Lost, SpeciesKind.Dog, new DateOnly(2026, 10, 19), new GeoPoint(54.7, 25.3), new byte[32]);
        listing.SyncPhotos([(ChainHarness.PhotoId(1), 0)]);
        listing.EnsureWork();
        _h.Repo.AddListing(listing);
        Serve(Document(version: 5, photos: 1));

        await Handler().HandleAsync(_name, Ct);

        _h.Calls.ShouldBe(1);
        _h.Repo.Processed[ChainHarness.ListingId].ShouldBe(5);
    }

    [Theory]
    [InlineData("Closed")]
    [InlineData("Removed")]
    [Trait("AC", "FEAT-007/US-5/S3")]
    public async Task Handle_HideStepFailedOnce_TheRedeliveryDeletesTheResultsAndSetsThePurgeMarker(string status)
    {
        Serve(Document(version: 5));
        await Handler().HandleAsync(_name, Ct);
        _results.Reset();
        _results.SetupSequence(r => r.DeleteResultsAsync(ChainHarness.ListingId, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new HttpRequestException("storage down"))
            .Returns(Task.CompletedTask);
        var since = ChainHarness.Now.AddHours(2);
        Serve(Document(version: 6, status: status, since: since));

        await Should.ThrowAsync<HttpRequestException>(() => Handler().HandleAsync(_name, Ct));
        _marker.Verify(m => m.SetNextDueAsync(since.AddDays(30), It.IsAny<CancellationToken>()), Times.Never);

        await Handler().HandleAsync(_name, Ct);

        _results.Verify(r => r.DeleteResultsAsync(ChainHarness.ListingId, It.IsAny<CancellationToken>()), Times.Exactly(2));
        _marker.Verify(m => m.SetNextDueAsync(since.AddDays(30), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-1/S8")]
    public async Task Handle_FinishedWork_ARedeliveryDoesNotRunTheChainAgain()
    {
        Serve(Document(version: 5, photos: 2));
        await Handler().HandleAsync(_name, Ct);
        var calls = _h.Calls;

        await Handler().HandleAsync(_name, Ct);

        _h.Calls.ShouldBe(calls);
        _h.Written.Count.ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-1/S8")]
    public async Task Handle_EveryTrigger_StartsFromTheDatabase()
    {
        Serve(Document(version: 5));

        await Handler().HandleAsync(_name, Ct);

        _h.Repo.Resets.ShouldBeGreaterThanOrEqualTo(2);
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-4/S3")]
    public async Task Handle_PermanentlyFailedPhoto_AfterTheAuthorAddsAPhoto_TheChainRunsAgain()
    {
        Serve(Document(version: 5, photos: 1));
        _h.Script(ExtractionResult.Failed(ExtractionStatus.PermanentFailure));
        await Handler().HandleAsync(_name, Ct);
        var first = _h.Repo.Listings[ChainHarness.ListingId].Photos.Single();
        first.State.ShouldBe(PhotoState.Failed);
        first.DeferredUntil.ShouldBeNull();
        _h.Written.Last().AnalysisState.ShouldBe("Failed");

        Serve(Document(version: 6, photos: 2));
        await Handler().HandleAsync(_name, Ct);

        var listing = _h.Repo.Listings[ChainHarness.ListingId];
        listing.Photos.ShouldAllBe(photo => photo.State == PhotoState.Analysed);
        first.FailCount.ShouldBe(0);
        _h.Written.Last().AnalysisState.ShouldBe("Analysed");
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-4/S3")]
    public async Task Handle_PermanentlyFailedPhoto_NewVersionWithTheSamePhotos_StaysFailedWithoutANewCall()
    {
        Serve(Document(version: 5, photos: 1));
        _h.Script(ExtractionResult.Failed(ExtractionStatus.PermanentFailure));
        await Handler().HandleAsync(_name, Ct);
        var calls = _h.Calls;

        Serve(Document(version: 6, photos: 1));
        await Handler().HandleAsync(_name, Ct);

        _h.Calls.ShouldBe(calls);
        _h.Repo.Listings[ChainHarness.ListingId].Photos.Single().State.ShouldBe(PhotoState.Failed);
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-4/S3")]
    public async Task Handle_DeferredPhoto_AfterTheOrderOfThePhotosChanged_GetsAFreshStart()
    {
        Serve(Document(version: 5, photos: 2));
        _h.Ai.MaxCallsPerCycle = 1;
        await Handler().HandleAsync(_name, Ct);
        var second = _h.Repo.Listings[ChainHarness.ListingId].Photos.Single(photo => photo.PhotoId == ChainHarness.PhotoId(2));
        second.State.ShouldBe(PhotoState.Deferred);
        _h.Ai.MaxCallsPerCycle = 10;

        var swapped = Document(version: 6, photos: 2) with
        {
            Photos =
            [
                new ListingStatePhotoV1(ChainHarness.PhotoId(2), 0, StateDocumentRules.PhotoBlobName(ChainHarness.ListingId, ChainHarness.PhotoId(2))),
                new ListingStatePhotoV1(ChainHarness.PhotoId(1), 1, StateDocumentRules.PhotoBlobName(ChainHarness.ListingId, ChainHarness.PhotoId(1))),
            ],
        };
        Serve(swapped);
        await Handler().HandleAsync(_name, Ct);

        second.State.ShouldBe(PhotoState.Analysed);
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-4/S3")]
    public void SyncPhotos_ReportsAddedRemovedAndReordered()
    {
        var listing = AiListing.Create(ChainHarness.ListingId);
        listing.SyncPhotos([(ChainHarness.PhotoId(1), 0), (ChainHarness.PhotoId(2), 1)]).Changed.ShouldBeTrue();
        listing.SyncPhotos([(ChainHarness.PhotoId(1), 0), (ChainHarness.PhotoId(2), 1)]).Changed.ShouldBeFalse();
        listing.SyncPhotos([(ChainHarness.PhotoId(2), 0), (ChainHarness.PhotoId(1), 1)]).Reordered.ShouldBeTrue();
        listing.SyncPhotos([(ChainHarness.PhotoId(2), 0)]).Removed.ShouldHaveSingleItem();
    }
}
