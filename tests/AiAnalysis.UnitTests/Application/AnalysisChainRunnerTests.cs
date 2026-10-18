using AiAnalysis.Application;
using AiAnalysis.Application.Abstractions;
using AiAnalysis.Domain;
using AiAnalysis.UnitTests.TestSupport;
using Moq;

namespace AiAnalysis.UnitTests.Application;

/// <summary>The analysis chain (BR-1, BR-10 to BR-13, US-1, US-4, US-7) with an in-memory database and a mocked model and embedding provider.</summary>
public sealed class AnalysisChainRunnerTests : IDisposable
{
    private static readonly DateTimeOffset _nextRun = new(2026, 10, 21, 0, 15, 0, TimeSpan.Zero);

    private readonly ChainHarness _h = new();

    public void Dispose() => _h.Dispose();

    private static ExtractionResult[] Three() =>
    [
        Outputs.Ok(Outputs.Animal("grey")),
        Outputs.Ok(Outputs.Addition(SameAnimalVerdict.Same, 0.9)),
        Outputs.Ok(Outputs.Addition(SameAnimalVerdict.Same, 0.9, colour: "white")),
    ];

    // ---- happy path and call counts ----

    [Fact]
    [Trait("AC", "FEAT-007/US-1/S1")]
    public async Task Run_ThreePhotos_MakesThreeModelCallsInOrderAndOneEmbedding()
    {
        var listing = _h.SeedListing(3);
        _h.Script(Three());

        await _h.RunAsync();

        _h.Calls.ShouldBe(3);
        _h.Requests.Select(request => request.Mode).ShouldBe([StepMode.Full, StepMode.Incremental, StepMode.Incremental]);
        _h.Requests[0].Known.ShouldBeNull();
        _h.Requests[1].Known.ShouldNotBeNull().Colours.Select(colour => colour.Value).ShouldBe(["grey"]);
        _h.Requests[2].Known.ShouldNotBeNull();
        _h.Embeddings.Verify(e => e.EmbedAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Once);
        _h.EmbeddedTexts.ShouldHaveSingleItem().ShouldContain("Colours: grey, white");
        listing.Photos.ShouldAllBe(photo => photo.State == PhotoState.Analysed);
        listing.Traits.ShouldNotBeNull().Colours.Select(colour => colour.Colour).ShouldBe(["grey", "white"]);
        listing.Embedding.ShouldNotBeNull().ModelId.ShouldBe("embedding-1");
        _h.Repo.Steps.Count.ShouldBe(3);
        _h.Repo.ClaudeCalls.Values.ShouldBe([3]);
        _h.Repo.EmbeddingCalls.Values.ShouldBe([1]);
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-1/S1")]
    public async Task Run_WritesTheResultDocumentWithTheStateAndNoMatches()
    {
        _h.SeedListing(2);

        await _h.RunAsync();

        var document = _h.Written.ShouldHaveSingleItem();
        document.ListingId.ShouldBe(ChainHarness.ListingId);
        document.AnalysisState.ShouldBe("Analysed");
        document.Notice.ShouldBeNull();
        document.Matches.ShouldBeEmpty();
        document.ModelId.ShouldBe("embedding-1");
        document.SourceVersion.ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-4/S1")]
    public async Task Run_Twice_IsIdempotent_NoCallsAndNoSecondEmbedding()
    {
        _h.SeedListing(3);
        _h.Script(Three());
        await _h.RunAsync();

        await _h.RunAsync();

        _h.Calls.ShouldBe(3);
        _h.Embeddings.Verify(e => e.EmbedAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Once);
        _h.Written.Count.ShouldBe(2);
    }

    // ---- step reuse after a photo was removed (BR-13) ----

    [Fact]
    [Trait("AC", "FEAT-007/US-4/S2")]
    public async Task Rebuild_FirstPhotoRemoved_EveryLaterStepIsMadeAgain()
    {
        var listing = _h.SeedListing(3);
        _h.Script(Three());
        await _h.RunAsync();
        _h.Requests.Clear();

        _h.ChangePhotos(listing, 2, 2, 3);
        _h.Script(Outputs.Ok(Outputs.Animal("black")), Outputs.Ok(Outputs.Addition(SameAnimalVerdict.Same, 0.9, colour: "white")));
        await _h.RunAsync();

        _h.Requests.Select(request => request.Mode).ShouldBe([StepMode.Full, StepMode.Incremental]);
        listing.Traits.ShouldNotBeNull().Colours.Select(colour => colour.Colour).ShouldBe(["black", "white"]);
        _h.Embeddings.Verify(e => e.EmbedAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-4/S2")]
    public async Task Rebuild_MiddlePhotoRemoved_FirstStepIsReusedOnlyTheLastIsMadeAgain()
    {
        var listing = _h.SeedListing(3);
        _h.Script(Three());
        await _h.RunAsync();
        _h.Requests.Clear();

        _h.ChangePhotos(listing, 2, 1, 3);
        _h.Script(Outputs.Ok(Outputs.Addition(SameAnimalVerdict.Same, 0.9, colour: "white")));
        await _h.RunAsync();

        _h.Calls.ShouldBe(1);
        _h.Requests.Single().Mode.ShouldBe(StepMode.Incremental);
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-4/S2")]
    public async Task Rebuild_LastPhotoRemoved_NoModelCall_AndTheEmbeddingIsMadeAgainBecauseTheTraitsChanged()
    {
        var listing = _h.SeedListing(3);
        _h.Script(Three());
        await _h.RunAsync();
        _h.Requests.Clear();

        _h.ChangePhotos(listing, 2, 1, 2);
        await _h.RunAsync();

        _h.Calls.ShouldBe(0);
        listing.Traits.ShouldNotBeNull().Colours.Select(colour => colour.Colour).ShouldBe(["grey"]);
        _h.Embeddings.Verify(e => e.EmbedAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-4/S2")]
    public async Task Rebuild_RemovedPhotoThatChangedNothing_NoCallAndNoNewEmbedding()
    {
        var listing = _h.SeedListing(3);
        _h.Script(Outputs.Ok(Outputs.Animal("grey")), Outputs.Ok(Outputs.Addition(SameAnimalVerdict.Same, 0.9)), Outputs.Ok(Outputs.Addition(SameAnimalVerdict.Same, 0.9)));
        await _h.RunAsync();
        _h.Requests.Clear();

        _h.ChangePhotos(listing, 2, 1, 2);
        await _h.RunAsync();

        _h.Calls.ShouldBe(0);
        _h.Embeddings.Verify(e => e.EmbedAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-4/S3")]
    public async Task Rebuild_AddedPhoto_OnlyTheNewPhotoCostsACall()
    {
        var listing = _h.SeedListing(2);
        _h.Script(Three());
        await _h.RunAsync();
        _h.Requests.Clear();

        _h.ChangePhotos(listing, 2, 1, 2, 3);
        _h.Script(Outputs.Ok(Outputs.Addition(SameAnimalVerdict.Same, 0.9, colour: "white")));
        await _h.RunAsync();

        _h.Calls.ShouldBe(1);
        listing.Photos.Count.ShouldBe(3);
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-4/S4")]
    public async Task Rebuild_LastPhotoRemoved_DeletesTheTraitsAndTheEmbedding()
    {
        var listing = _h.SeedListing(1);
        await _h.RunAsync();
        listing.Traits.ShouldNotBeNull();
        listing.Embedding.ShouldNotBeNull();

        _h.ChangePhotos(listing, 2);
        await _h.RunAsync();

        listing.Traits.ShouldBeNull();
        listing.Embedding.ShouldBeNull();
        _h.Written.Last().AnalysisState.ShouldBe("Pending");
    }

    // ---- outcomes (US-1, BR-12) ----

    [Fact]
    [Trait("AC", "FEAT-007/US-1/S2")]
    public async Task Run_FirstPhotoNotAnimal_TheNextUsablePhotoGetsTheFullAnalysis()
    {
        var listing = _h.SeedListing(2);
        _h.Script(Outputs.Ok(StepOutput.Nothing(StepOutcome.NotAnimal)), Outputs.Ok(Outputs.Animal("brown")));

        await _h.RunAsync();

        _h.Requests.Select(request => request.Mode).ShouldBe([StepMode.Full, StepMode.Full]);
        listing.Traits.ShouldNotBeNull().Colours.Select(colour => colour.Colour).ShouldBe(["brown"]);
        _h.Written.Single().AnalysisState.ShouldBe("Analysed");
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-1/S3")]
    public async Task Run_NoUsablePhoto_ListingIsUnusable_NoEmbedding()
    {
        var listing = _h.SeedListing(2);
        _h.Script(Outputs.Ok(StepOutput.Nothing(StepOutcome.Unusable)), Outputs.Ok(StepOutput.Nothing(StepOutcome.NotAnimal)));

        await _h.RunAsync();

        listing.Embedding.ShouldBeNull();
        listing.Traits.ShouldBeNull();
        _h.Written.Single().AnalysisState.ShouldBe("Unusable");
        _h.Embeddings.Verify(e => e.EmbedAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-1/S4")]
    public async Task Run_DifferentSpeciesPhoto_IsExcludedAndTheListingGetsTheNotice()
    {
        var listing = _h.SeedListing(3);
        _h.Script(
            Outputs.Ok(Outputs.Animal("grey")),
            Outputs.Ok(Outputs.Addition(SameAnimalVerdict.DifferentSpecies, 0.95, colour: "orange")),
            Outputs.Ok(Outputs.Addition(SameAnimalVerdict.Same, 0.9)));

        await _h.RunAsync();

        listing.Photos.Single(photo => photo.PhotoId == ChainHarness.PhotoId(2)).State.ShouldBe(PhotoState.DifferentAnimal);
        listing.Traits.ShouldNotBeNull().Colours.Select(colour => colour.Colour).ShouldBe(["grey"]);
        _h.Written.Single().Notice.ShouldBe("DifferentAnimalPhoto");
        _h.Requests[2].Mode.ShouldBe(StepMode.Incremental);
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-1/S4")]
    public async Task Run_DifferentIndividualBelowTheThreshold_StaysInTheMerge()
    {
        var listing = _h.SeedListing(2);
        _h.Script(Outputs.Ok(Outputs.Animal("grey")), Outputs.Ok(Outputs.Addition(SameAnimalVerdict.DifferentIndividual, 0.6, colour: "white")));

        await _h.RunAsync();

        listing.Photos.ShouldAllBe(photo => photo.State == PhotoState.Analysed);
        listing.Traits.ShouldNotBeNull().Colours.Select(colour => colour.Colour).ShouldBe(["grey", "white"]);
        _h.Written.Single().Notice.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-1/S5")]
    public async Task Run_ModelRefusal_StoresAnUnusableStepAndStopsNothingElse()
    {
        var listing = _h.SeedListing(1);
        _h.Script(ExtractionResult.Declined(ChainHarness.Usage));

        await _h.RunAsync();

        _h.Repo.Steps.ShouldHaveSingleItem().Outcome.ShouldBe(StepOutcome.Unusable);
        listing.Photos.Single().State.ShouldBe(PhotoState.Analysed);
        _h.Written.Single().AnalysisState.ShouldBe("Unusable");
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-1/S6")]
    public async Task Run_ProviderFailsAfterTheRetries_PhotoIsFailedWithARetryAtTheNextDailyRun()
    {
        var listing = _h.SeedListing(1);
        _h.Script(ExtractionResult.Failed(ExtractionStatus.TransientFailure));

        await _h.RunAsync();

        var photo = listing.Photos.Single();
        photo.State.ShouldBe(PhotoState.Failed);
        photo.FailCount.ShouldBe(1);
        photo.DeferredUntil.ShouldBe(_nextRun);
        _h.MarkerDue.ShouldContain(_nextRun);
        _h.Written.Single().AnalysisState.ShouldBe("Failed");
        _h.Embeddings.Verify(e => e.EmbedAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-1/S6")]
    public async Task Run_NextDay_RetriesAFailedPhotoOnce_ThenItStaysFailed()
    {
        var listing = _h.SeedListing(1);
        _h.Script(ExtractionResult.Failed(ExtractionStatus.TransientFailure), ExtractionResult.Failed(ExtractionStatus.TransientFailure));
        await _h.RunAsync();

        _h.Time.SetUtcNow(_nextRun.AddMinutes(1));
        await _h.RunAsync();

        var photo = listing.Photos.Single();
        _h.Calls.ShouldBe(2);
        photo.State.ShouldBe(PhotoState.Failed);
        photo.FailCount.ShouldBe(2);
        photo.DeferredUntil.ShouldBeNull();

        _h.Time.SetUtcNow(_nextRun.AddDays(2));
        await _h.RunAsync();
        _h.Calls.ShouldBe(2);
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-1/S6")]
    public async Task Run_ProviderRejectsTheRequest_NoAutomaticRetry()
    {
        var listing = _h.SeedListing(1);
        _h.Script(ExtractionResult.Failed(ExtractionStatus.PermanentFailure));

        await _h.RunAsync();

        var photo = listing.Photos.Single();
        photo.State.ShouldBe(PhotoState.Failed);
        photo.DeferredUntil.ShouldBeNull();
        _h.MarkerDue.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-1/S6")]
    public async Task Run_PhotoBlobMissing_PhotoIsFailedWithoutAModelCall()
    {
        var listing = _h.SeedListing(1);
        _h.Photos.Setup(p => p.ReadAsync(It.IsAny<string>(), It.IsAny<int>(), It.IsAny<CancellationToken>())).ReturnsAsync((byte[]?)null);

        await _h.RunAsync();

        _h.Calls.ShouldBe(0);
        listing.Photos.Single().State.ShouldBe(PhotoState.Failed);
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-1/S7")]
    public async Task Run_ReadsThePhotoByTheBlobNameBuiltFromTheIds()
    {
        _h.SeedListing(1);

        await _h.RunAsync();

        _h.Photos.Verify(p => p.ReadAsync($"listings/{ChainHarness.ListingId:N}/{ChainHarness.PhotoId(1):N}/full.jpg", _h.Ai.MaxImageBytes, It.IsAny<CancellationToken>()), Times.Once);
    }

    // ---- guards (US-7) ----

    [Fact]
    [Trait("AC", "FEAT-007/US-7/S1")]
    public async Task Run_KeyMissing_NoModelCall_PhotosStayPending_OneWarningPerInstance()
    {
        using var harness = new ChainHarness(keyPresent: false);
        var listing = harness.SeedListing(2);

        await harness.RunAsync();
        await harness.RunAsync();

        harness.Calls.ShouldBe(0);
        listing.Photos.ShouldAllBe(photo => photo.State == PhotoState.Pending);
        harness.AvailabilityLogger.Collector.GetSnapshot().Count(record => record.Id.Id == 9001).ShouldBe(1);
        harness.Written.Last().AnalysisState.ShouldBe("Pending");
        harness.MarkerDue.ShouldContain(_nextRun);
        harness.Embeddings.Verify(e => e.EmbedAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        harness.Repo.ClaudeCalls.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-7/S2")]
    public async Task Run_KillSwitchOff_NoModelCall_StateIsDisabled()
    {
        using var harness = new ChainHarness(enabled: false);
        harness.SeedListing(1);

        await harness.RunAsync();

        harness.Calls.ShouldBe(0);
        harness.Written.Single().AnalysisState.ShouldBe("Disabled");
        harness.AvailabilityLogger.Collector.GetSnapshot().ShouldContain(record => record.Id.Id == 9002);
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-7/S3")]
    public async Task Run_DailyCapReached_CutsTheChain_EmbedsWhatItHas_AndResumesTheNextDay()
    {
        _h.Ai.DailyClaudeCallCap = 2;
        var listing = _h.SeedListing(3);
        _h.Script(Three());

        await _h.RunAsync();

        _h.Calls.ShouldBe(2);
        var third = listing.Photos.Single(photo => photo.PhotoId == ChainHarness.PhotoId(3));
        third.State.ShouldBe(PhotoState.Deferred);
        third.DeferredUntil.ShouldBe(_nextRun);
        _h.MarkerDue.ShouldContain(_nextRun);
        listing.Embedding.ShouldNotBeNull();
        _h.Written.Single().AnalysisState.ShouldBe("Analysed");

        _h.Time.SetUtcNow(_nextRun.AddMinutes(5));
        _h.Script(Outputs.Ok(Outputs.Addition(SameAnimalVerdict.Same, 0.9, colour: "white")));
        await _h.RunAsync();

        _h.Calls.ShouldBe(3);
        third.State.ShouldBe(PhotoState.Analysed);
        _h.Embeddings.Verify(e => e.EmbedAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-7/S4")]
    public async Task Run_AuthorCapReached_DefersTheNextPhotoUntilTheOldestCallLeavesTheWindow()
    {
        _h.Ai.PerUserCallsPer24Hours = 1;
        var listing = _h.SeedListing(2);
        _h.Script(Three());

        await _h.RunAsync();

        _h.Calls.ShouldBe(1);
        var second = listing.Photos.Single(photo => photo.PhotoId == ChainHarness.PhotoId(2));
        second.State.ShouldBe(PhotoState.Deferred);
        second.DeferredUntil.ShouldBe(_nextRun.AddDays(1));
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-7/S5")]
    public async Task Run_TooManyCyclesToday_DefersThePhotosToTomorrow()
    {
        _h.Ai.MaxCyclesPerListingPerDay = 1;
        var listing = _h.SeedListing(2);
        await _h.RunAsync();
        var callsAfterFirstCycle = _h.Calls;

        _h.ChangePhotos(listing, 2, 1, 2, 3);
        await _h.RunAsync();

        _h.Calls.ShouldBe(callsAfterFirstCycle);
        listing.Photos.Single(photo => photo.PhotoId == ChainHarness.PhotoId(3)).State.ShouldBe(PhotoState.Deferred);
        _h.MarkerDue.ShouldContain(_nextRun);
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-7/S1")]
    public async Task Run_KeyRejectedByTheProvider_PhotoStaysPending_AndNoFurtherCallIsMade()
    {
        var listing = _h.SeedListing(1);
        _h.Script(ExtractionResult.Failed(ExtractionStatus.KeyInvalid));

        await _h.RunAsync();
        await _h.RunAsync();

        _h.Calls.ShouldBe(1);
        listing.Photos.Single().State.ShouldBe(PhotoState.Pending);
        _h.Availability.Current.ShouldBe(AiAnalysis.Application.Guards.AiAvailabilityState.KeyInvalid);
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-7/S6")]
    public async Task Run_LogsTheStepsAndTheDayTotal_WithIdsCodesAndNumbersOnly()
    {
        _h.SeedListing(2);
        _h.Script(Three());

        await _h.RunAsync();

        var records = _h.RunnerLogger.Collector.GetSnapshot();
        records.Count(record => record.Id.Id == 9111).ShouldBe(2);
        records.Single(record => record.Id.Id == 9140).Message.ShouldContain("2 model calls");
        records.ShouldNotContain(record => record.Message.Contains("grey", StringComparison.Ordinal));
        records.ShouldNotContain(record => record.Message.Contains("a-test-key", StringComparison.Ordinal));
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-7/S6")]
    public async Task Run_RecordsTokensAndCostPerStepAndPerDay()
    {
        _h.SeedListing(3);
        _h.Script(Three());

        await _h.RunAsync();

        _h.Repo.Steps.ShouldAllBe(step => step.InputTokens == 100 && step.OutputTokens == 50 && step.CostMicroUsd == 35);
        _h.Repo.CostMicroUsd.Values.ShouldBe([105]);
    }

    // ---- leases, versions, failures ----

    [Fact]
    [Trait("AC", "FEAT-007/US-1/S8")]
    public async Task Run_LeaseHeldByAnotherInvocation_DoesNothing()
    {
        _h.SeedListing(2);
        _h.Repo.HoldLease(ChainHarness.ListingId, ChainHarness.Now.AddMinutes(3));

        await _h.RunAsync();

        _h.Calls.ShouldBe(0);
        _h.Written.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-1/S8")]
    public async Task Run_ExpiredLease_IsTakenOver()
    {
        _h.SeedListing(1);
        _h.Repo.HoldLease(ChainHarness.ListingId, ChainHarness.Now.AddMinutes(-1));

        await _h.RunAsync();

        _h.Calls.ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-1/S8")]
    public async Task Run_NewerVersionRequestedMeanwhile_RunsAgainBeforeReleasing()
    {
        _h.SeedListing(2);
        _h.Repo.ReleaseDeniedTimes = 1;

        await _h.RunAsync();

        _h.Written.Count.ShouldBe(2);
        _h.Calls.ShouldBe(2);
        _h.Repo.Processed[ChainHarness.ListingId].ShouldBeGreaterThanOrEqualTo(1);
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-1/S8")]
    public async Task Run_EmbeddingFails_TheLeaseIsGivenUpAndTheExceptionPropagates()
    {
        _h.SeedListing(1);
        _h.Embeddings.Setup(e => e.EmbedAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ThrowsAsync(new HttpRequestException("secret detail"));

        await Should.ThrowAsync<HttpRequestException>(_h.RunAsync);

        _h.Repo.Abandoned.ShouldBe(1);
        _h.Written.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-5/S3")]
    public async Task Run_ClosedListing_DoesNothing()
    {
        var listing = _h.SeedListing(2);
        listing.ApplyState(2, AiListingStatus.Closed, ChainHarness.Now, listing.ListingType, listing.Species, listing.OccurredOn, listing.Location, listing.AuthorRef);

        await _h.RunAsync();

        _h.Calls.ShouldBe(0);
        _h.Written.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-1/S1")]
    public async Task Run_StoredStepWithAnUnreadableResult_IsMadeAgain()
    {
        var listing = _h.SeedListing(1);
        var key = AiAnalysis.Application.Chain.ChainKey.Compute([], "prompt-1", "model-1");
        _h.Repo.AddSeededStep(new PhotoStep(ChainHarness.PhotoId(1), key, "prompt-1", "model-1", StepMode.Full, Outputs.Animal("grey"), "not json", default, ChainHarness.Now));

        await _h.RunAsync();

        _h.Calls.ShouldBe(1);
        listing.Photos.Single().State.ShouldBe(PhotoState.Analysed);
        _h.Repo.Steps.ShouldHaveSingleItem().ResultJson.ShouldNotBe("not json");
    }

    // ---- review fixes: fresh state per cycle, billed retries, author budget ----

    [Fact]
    [Trait("AC", "FEAT-007/US-1/S8")]
    public async Task Run_EveryCycleStartsFromTheDatabase_NotFromTheTrackedCopyOfTheLastOne()
    {
        _h.SeedListing(2);
        _h.Repo.ReleaseDeniedTimes = 2;

        await _h.RunAsync();

        _h.Repo.Resets.ShouldBe(3);
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-7/S3")]
    public async Task Run_BilledRetriesOfAStep_CountAgainstTheDailyAndTheAuthorCap()
    {
        _h.SeedListing(1);
        _h.Script(new ExtractionResult(ExtractionStatus.Succeeded, Outputs.Animal("grey"), ChainHarness.Usage, 3));

        await _h.RunAsync();

        _h.Repo.ClaudeCalls.Values.ShouldBe([3]);
        _h.Repo.AuthorCalls.Count.ShouldBe(3);
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-7/S3")]
    public async Task Run_FailedStepWithBilledRetries_StillCountsThem()
    {
        _h.SeedListing(1);
        _h.Script(ExtractionResult.Failed(ExtractionStatus.TransientFailure, calls: 4));

        await _h.RunAsync();

        _h.Repo.ClaudeCalls.Values.ShouldBe([4]);
        _h.Repo.AuthorCalls.Count.ShouldBe(4);
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-7/S4")]
    public async Task Run_AuthorBudgetSurvivesDeletingAndCreatingTheListingAgain()
    {
        _h.Ai.PerUserCallsPer24Hours = 1;
        _h.SeedListing(1);
        await _h.RunAsync();
        await _h.Repo.DeleteListingAsync(ChainHarness.ListingId, TestContext.Current.CancellationToken);

        var again = _h.SeedListing(1);
        await _h.RunAsync();

        _h.Calls.ShouldBe(1);
        again.Photos.Single().State.ShouldBe(PhotoState.Deferred);
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-7/S3")]
    public async Task Run_DailyCapRefusesAfterTheAuthorSlot_TheAuthorSlotIsGivenBack()
    {
        _h.Ai.DailyClaudeCallCap = 1;
        _h.SeedListing(2);

        await _h.RunAsync();

        _h.Calls.ShouldBe(1);
        _h.Repo.AuthorCalls.Count.ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-1/S7")]
    public async Task Run_MissingPhotoBlob_UsesUpNoSlotOfAnyCap()
    {
        _h.SeedListing(1);
        _h.Photos.Setup(p => p.ReadAsync(It.IsAny<string>(), It.IsAny<int>(), It.IsAny<CancellationToken>())).ReturnsAsync((byte[]?)null);

        await _h.RunAsync();

        _h.Calls.ShouldBe(0);
        _h.Repo.ClaudeCalls.ShouldBeEmpty();
        _h.Repo.AuthorCalls.ShouldBeEmpty();
    }
}
