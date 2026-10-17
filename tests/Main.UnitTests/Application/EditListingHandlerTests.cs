using Main.Application.Abstractions;
using Main.Application.Listings.Edit;
using Main.Application.Photos;
using Main.Application.Results;
using Main.Domain;
using Main.Domain.Listings;
using Main.UnitTests.TestSupport;
using Microsoft.Extensions.Logging;
using Moq;

namespace Main.UnitTests.Application;

/// <summary>The edit use case with strict collaborators (US-3, US-2/S5, US-8/S2).</summary>
public sealed class EditListingHandlerTests : IDisposable
{
    private static readonly Guid _new1 = Guid.Parse("eeeeeeee-0000-0000-0000-000000000001");
    private static readonly Guid _new2 = Guid.Parse("eeeeeeee-0000-0000-0000-000000000002");

    private readonly ManageListingFixture _fixture = new();

    public void Dispose() => _fixture.Dispose();

    private Task<OperationResult<Main.Application.Listings.Details.ListingDetailsView>> Run(EditListingCommand command) =>
        _fixture.EditHandler().HandleAsync(command, TestContext.Current.CancellationToken);

    private void NoStoreOrImageCalls()
    {
        _fixture.Images.VerifyNoOtherCalls();
        _fixture.Store.VerifyNoOtherCalls();
        _fixture.Outbox.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-3/S1")]
    public async Task Handle_ChangeTextAddAPhoto_SavesOnceWritesAnOutboxRowForTheNewPhotoOnly()
    {
        var stored = ManageListingFixture.StoredListing(photos: 2);
        _fixture.WithRow(stored).WithTransaction(stored).WithChecksPassing().WithDeletes().WithNewIds(_new1);

        var result = await Run(ManageListingFixture.Edit(newPhotos: 1));

        result.Status.ShouldBe(ResultStatus.Ok);
        result.Value.Description.ShouldBe("Updated text");
        result.Value.Photos.Count.ShouldBe(3);
        result.Value.Photos.Select(photo => photo.Id).ShouldContain(_new1);
        result.Value.IsAuthor.ShouldBeTrue();
        _fixture.OutboxRows.ShouldBe([(ListingBuilder.ListingId, _new1)]);
        _fixture.Commits.ShouldBe(1);
        _fixture.Journal.Count(entry => entry == "upload").ShouldBe(2);
        _fixture.Journal.Where(entry => entry.StartsWith("delete", StringComparison.Ordinal)).ShouldBeEmpty();
        _fixture.EditLogger.Collector.GetSnapshot().Single(r => r.Id.Id == 8103).Message.ShouldContain("edited");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-3/S1")]
    public async Task Handle_RemovedPhotoBlobsAreDeletedOnlyAfterTheCommit()
    {
        var stored = ManageListingFixture.StoredListing(photos: 3);
        var removed = stored.Photos[1].Id;
        _fixture.WithRow(stored).WithTransaction(stored).WithChecksPassing().WithDeletes().WithNewIds(_new1);

        var result = await Run(ManageListingFixture.Edit(newPhotos: 1, remove: [removed]));

        result.Status.ShouldBe(ResultStatus.Ok);
        result.Value.Photos.Select(photo => photo.Id).ShouldNotContain(removed);
        var save = _fixture.Journal.IndexOf("save");
        var delete = _fixture.Journal.IndexOf($"delete:{removed}");
        save.ShouldBeGreaterThanOrEqualTo(0);
        delete.ShouldBeGreaterThan(save);
        _fixture.Store.Verify(s => s.DeleteAsync(ListingBuilder.ListingId, removed, It.IsAny<CancellationToken>()), Times.Once);
        _fixture.OutboxRows.Select(row => row.PhotoId).ShouldBe([_new1]);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-3/S5")]
    public async Task Handle_ListingOfSomeoneElse_Is404AndNothingIsReadOrCalled()
    {
        var stored = ManageListingFixture.StoredListing(authorId: Guid.Parse("99999999-9999-9999-9999-999999999999"));
        _fixture.WithRow(stored);

        var result = await Run(ManageListingFixture.Edit(newPhotos: 1));

        result.Status.ShouldBe(ResultStatus.NotFound);
        NoStoreOrImageCalls();
        _fixture.UnitOfWork.VerifyNoOtherCalls();
        _fixture.Listings.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-3/S5")]
    public async Task Handle_UnknownAndDeletedListing_Are404()
    {
        _fixture.Queries.Setup(q => q.GetPublicAsync(ListingBuilder.ListingId, It.IsAny<CancellationToken>())).ReturnsAsync((PublicListingRow?)null);
        (await Run(ManageListingFixture.Edit())).Status.ShouldBe(ResultStatus.NotFound);

        var deleted = ManageListingFixture.StoredListing();
        deleted.Delete(ListingBuilder.Now);
        _fixture.Queries.Setup(q => q.GetPublicAsync(ListingBuilder.ListingId, It.IsAny<CancellationToken>())).ReturnsAsync(ManageListingFixture.RowOf(deleted));
        (await Run(ManageListingFixture.Edit())).Status.ShouldBe(ResultStatus.NotFound);
        NoStoreOrImageCalls();
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-3/S3")]
    [Trait("AC", "FEAT-005/US-3/S6")]
    [InlineData(ListingStatus.Closed)]
    [InlineData(ListingStatus.Removed)]
    public async Task Handle_ClosedOrRemovedListing_Is409NotEditableBeforeAnyImageWork(ListingStatus status)
    {
        var stored = ManageListingFixture.StoredListing();
        typeof(Listing).GetProperty(nameof(Listing.Status))!.SetValue(stored, status);
        _fixture.WithRow(stored);

        var result = await Run(ManageListingFixture.Edit(newPhotos: 2));

        result.Status.ShouldBe(ResultStatus.Conflict);
        result.Code.ShouldBe(DomainErrorCodes.ListingNotEditable);
        NoStoreOrImageCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-3/S8")]
    public async Task Handle_StaleVersion_Is409ListingModifiedAndTheNewBlobsAreDeleted()
    {
        var stored = ManageListingFixture.StoredListing(photos: 2);
        _fixture.WithRow(stored).WithTransaction(stored).WithChecksPassing().WithDeletes().WithNewIds(_new1);

        var result = await Run(ManageListingFixture.Edit(newPhotos: 1, remove: [stored.Photos[0].Id], version: [1, 2, 3]));

        result.Status.ShouldBe(ResultStatus.Conflict);
        result.Code.ShouldBe(DomainErrorCodes.ListingModified);
        _fixture.Commits.ShouldBe(0);
        _fixture.Journal.ShouldNotContain("save");
        _fixture.Journal.Where(entry => entry.StartsWith("delete", StringComparison.Ordinal)).ShouldBe([$"delete:{_new1}"]);
        _fixture.Store.Verify(s => s.DeleteAsync(It.IsAny<Guid>(), stored.Photos[0].Id, It.IsAny<CancellationToken>()), Times.Never);
        stored.Description.ShouldBe("Friendly grey cat");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-3/S8")]
    public async Task Handle_ConcurrentChangeFoundBySave_Is409ListingModifiedWithCleanupOfTheNewBlobsOnly()
    {
        var stored = ManageListingFixture.StoredListing(photos: 2);
        _fixture.WithRow(stored).WithTransaction(stored, saveFailure: new ListingConcurrencyException()).WithChecksPassing().WithDeletes().WithNewIds(_new1);

        var result = await Run(ManageListingFixture.Edit(newPhotos: 1, remove: [stored.Photos[0].Id]));

        result.Status.ShouldBe(ResultStatus.Conflict);
        result.Code.ShouldBe(DomainErrorCodes.ListingModified);
        _fixture.Journal.Where(entry => entry.StartsWith("delete", StringComparison.Ordinal)).ShouldBe([$"delete:{_new1}"]);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-3/S7")]
    public async Task Handle_RemovingTheLastPhotoOfAFoundListing_Is400BeforeAnyImageWork()
    {
        var stored = ManageListingFixture.StoredListing(photos: 1);
        _fixture.WithRow(stored);

        var result = await Run(ManageListingFixture.Edit(remove: [stored.Photos[0].Id]));

        result.Status.ShouldBe(ResultStatus.Invalid);
        result.Errors["photos"].ShouldBe([DomainErrorCodes.PhotosFoundNeedsOne]);
        NoStoreOrImageCalls();
        _fixture.UnitOfWork.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-8/S2")]
    public async Task Handle_FourExistingPlusTwoNew_Is400TooManyBeforeAnyImageWork()
    {
        var stored = ManageListingFixture.StoredListing(photos: 4);
        _fixture.WithRow(stored);

        var result = await Run(ManageListingFixture.Edit(newPhotos: 2));

        result.Status.ShouldBe(ResultStatus.Invalid);
        result.Errors["photos"].ShouldBe([DomainErrorCodes.PhotosTooMany]);
        NoStoreOrImageCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-3/S1")]
    public async Task Handle_RemovingAPhotoOfAnotherListing_Is400()
    {
        var stored = ManageListingFixture.StoredListing(photos: 2);
        _fixture.WithRow(stored);

        var result = await Run(ManageListingFixture.Edit(remove: [Guid.NewGuid()]));

        result.Status.ShouldBe(ResultStatus.Invalid);
        result.Errors.ShouldContainKey("removePhotoIds");
        NoStoreOrImageCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S5")]
    public async Task Handle_InvalidFields_AreAllReportedAndNothingIsCalled()
    {
        var command = ManageListingFixture.Edit(version: [], showPhone: true, phone: "abc", description: new string('a', 2001)) with { AreaText = ",,," };

        var result = await Run(command);

        result.Status.ShouldBe(ResultStatus.Invalid);
        result.Errors.Keys.ShouldBe(["version", "areaText", "description", "phone"], ignoreOrder: true);
        _fixture.Queries.VerifyNoOtherCalls();
        NoStoreOrImageCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-2/S4")]
    public async Task Handle_PhoneWithoutShowPhone_IsIgnoredButAnInvalidSharedPhoneIsRefused()
    {
        var stored = ManageListingFixture.StoredListing();
        _fixture.WithRow(stored).WithTransaction(stored);

        var result = await Run(ManageListingFixture.Edit(showPhone: false, phone: "abc"));

        result.Status.ShouldBe(ResultStatus.Ok);
        result.Value.PhoneShared.ShouldBeFalse();
        stored.ContactPhone.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-2/S3")]
    public async Task Handle_SharingEmailAndPhone_SetsTheConsent()
    {
        var stored = ManageListingFixture.StoredListing();
        _fixture.WithRow(stored).WithTransaction(stored);

        var result = await Run(ManageListingFixture.Edit(showEmail: true, showPhone: true, phone: " +37060000000 "));

        result.Value.EmailShared.ShouldBeTrue();
        result.Value.PhoneShared.ShouldBeTrue();
        result.Value.AuthorOnly!.ContactPhone.ShouldBe("+37060000000");
        stored.ContactPhone.ShouldBe("+37060000000");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-2/S5")]
    public async Task Handle_WithdrawingConsent_ErasesTheValuesInTheSavedAggregate()
    {
        var stored = ManageListingFixture.StoredListing();
        stored.SetContact(showEmail: true, "+37060000000");
        _fixture.WithRow(stored).WithTransaction(stored);

        var result = await Run(ManageListingFixture.Edit(showEmail: false, showPhone: false, phone: "+37060000000"));

        result.Value.EmailShared.ShouldBeFalse();
        result.Value.PhoneShared.ShouldBeFalse();
        (stored.ShowEmail, stored.ContactPhone).ShouldBe((false, null));
        result.Value.AuthorOnly!.ContactPhone.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-3/S1")]
    public async Task Handle_ChangedPoint_GivesANewPublicLocation()
    {
        var stored = ManageListingFixture.StoredListing();
        var before = stored.PublicLocation;
        _fixture.WithRow(stored).WithTransaction(stored);

        var result = await Run(ManageListingFixture.Edit() with { Latitude = 55.0, Longitude = 25.9 });

        stored.PublicLocation.ShouldNotBe(before);
        result.Value.ApproximateLatitude.ShouldBe(stored.PublicLocation.Latitude);
        result.Value.AuthorOnly!.ExactLatitude.ShouldBe(55.0);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S4")]
    public async Task Handle_AnInvalidNewPhoto_IsFoundByTheHeaderCheckBeforeAnyDecodeAndNothingIsUploaded()
    {
        var stored = ManageListingFixture.StoredListing(photos: 1);
        _fixture.WithRow(stored);
        _fixture.Images.SetupSequence(i => i.CheckAsync(It.IsAny<Stream>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((RejectedImage?)null)
            .ReturnsAsync(new RejectedImage(PhotoErrorCodes.InvalidImage));

        var result = await Run(ManageListingFixture.Edit(newPhotos: 2));

        result.Status.ShouldBe(ResultStatus.Invalid);
        result.Errors.ShouldContainKey("photos[1]");
        _fixture.Images.Verify(i => i.ProcessAsync(It.IsAny<Stream>(), It.IsAny<CancellationToken>()), Times.Never);
        _fixture.Store.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S4")]
    public async Task Handle_ARejectedPhotoAtDecoding_IsInvalidWithNoUpload()
    {
        var stored = ManageListingFixture.StoredListing(photos: 1);
        _fixture.WithRow(stored);
        _fixture.Images.Setup(i => i.CheckAsync(It.IsAny<Stream>(), It.IsAny<CancellationToken>())).ReturnsAsync((RejectedImage?)null);
        _fixture.Images.Setup(i => i.ProcessAsync(It.IsAny<Stream>(), It.IsAny<CancellationToken>())).ReturnsAsync(new RejectedImage(PhotoErrorCodes.InvalidImage));

        var result = await Run(ManageListingFixture.Edit(newPhotos: 1));

        result.Errors["photos[0]"].ShouldBe([PhotoErrorCodes.InvalidImage]);
        _fixture.Store.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Handle_DecoderBusy_Is503WithTheBusyCode()
    {
        var stored = ManageListingFixture.StoredListing(photos: 1);
        _fixture.WithRow(stored);
        _fixture.Images.Setup(i => i.CheckAsync(It.IsAny<Stream>(), It.IsAny<CancellationToken>())).ReturnsAsync((RejectedImage?)null);
        _fixture.Images.Setup(i => i.ProcessAsync(It.IsAny<Stream>(), It.IsAny<CancellationToken>())).ThrowsAsync(new ImageProcessingBusyException());

        var result = await Run(ManageListingFixture.Edit(newPhotos: 1));

        result.Status.ShouldBe(ResultStatus.Unavailable);
        result.Code.ShouldBe(ResultCodes.ImageProcessingBusy);
        _fixture.Store.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Handle_UploadFailure_Is503PhotoStoreAndTheStartedBlobsAreDeleted()
    {
        var stored = ManageListingFixture.StoredListing(photos: 1);
        _fixture.WithRow(stored).WithChecksPassing().WithDeletes().WithNewIds(_new1);
        _fixture.Store.Setup(s => s.UploadAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), PhotoSize.Full, It.IsAny<ReadOnlyMemory<byte>>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new PhotoStoreUnavailableException());

        var result = await Run(ManageListingFixture.Edit(newPhotos: 1));

        result.Status.ShouldBe(ResultStatus.Unavailable);
        result.Code.ShouldBe(ResultCodes.PhotoStoreUnavailable);
        _fixture.Journal.ShouldContain($"delete:{_new1}");
        _fixture.UnitOfWork.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-3/S1")]
    public async Task Handle_DomainRuleBrokenInsideTheTransaction_IsReportedAndTheNewBlobsAreDeleted()
    {
        // The pre-check saw an Active listing; by the time of the transaction it is Closed (a race): the aggregate refuses.
        var preCheck = ManageListingFixture.StoredListing(photos: 1);
        var stored = ManageListingFixture.StoredListing(photos: 1);
        stored.Close(CloseReason.Other, ListingBuilder.Now);
        _fixture.WithRow(preCheck).WithTransaction(stored).WithChecksPassing().WithDeletes().WithNewIds(_new1);

        var result = await Run(ManageListingFixture.Edit(newPhotos: 1));

        result.Status.ShouldBe(ResultStatus.Conflict);
        result.Code.ShouldBe(DomainErrorCodes.ListingNotEditable);
        _fixture.Journal.ShouldContain($"delete:{_new1}");
    }

    [Fact]
    public async Task Handle_OwnerChangedBeforeTheTransaction_Is404AndTheNewBlobsAreDeleted()
    {
        var preCheck = ManageListingFixture.StoredListing(photos: 1);
        _fixture.WithRow(preCheck).WithTransaction(null).WithChecksPassing().WithDeletes().WithNewIds(_new1);

        var result = await Run(ManageListingFixture.Edit(newPhotos: 1));

        result.Status.ShouldBe(ResultStatus.NotFound);
        _fixture.Journal.ShouldContain($"delete:{_new1}");
    }

    [Fact]
    public async Task Handle_FailureWithoutNewPhotos_Is503AndAsksNothingMore()
    {
        var stored = ManageListingFixture.StoredListing();
        _fixture.WithRow(stored).WithTransaction(stored, saveFailure: new TimeoutException("db.internal anna@example.com"));

        var result = await Run(ManageListingFixture.Edit());

        result.Status.ShouldBe(ResultStatus.Unavailable);
        result.Code.ShouldBe(ResultCodes.DatabaseUnavailable);
        var log = _fixture.EditLogger.Collector.GetSnapshot().Single(r => r.Id.Id == 8202);
        log.Exception.ShouldBeNull();
        log.Message.ShouldNotContain("db.internal");
        log.Message.ShouldNotContain("anna@example.com");
        _fixture.Queries.Verify(q => q.GetPublicAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-3/S1")]
    public async Task Handle_CommitAnswerLostButTheNewPhotosAreStored_ReturnsTheListingAndKeepsTheBlobs()
    {
        var stored = ManageListingFixture.StoredListing(photos: 1);
        _fixture.WithRow(stored).WithTransaction(stored, saveFailure: new TimeoutException("connection lost")).WithChecksPassing().WithDeletes().WithNewIds(_new1);
        var after = ManageListingFixture.RowOf(stored) with { Photos = [new PhotoRef(stored.Photos[0].Id, 0), new PhotoRef(_new1, 1)] };
        _fixture.Queries.SetupSequence(q => q.GetPublicAsync(ListingBuilder.ListingId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(ManageListingFixture.RowOf(stored))
            .ReturnsAsync(after);
        _fixture.Queries.Setup(q => q.GetAuthorOnlyAsync(ListingBuilder.ListingId, ListingBuilder.AuthorId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(RowBuilder.AuthorOnly());

        var result = await Run(ManageListingFixture.Edit(newPhotos: 1));

        result.Status.ShouldBe(ResultStatus.Ok);
        result.Value.Photos.Select(photo => photo.Id).ShouldContain(_new1);
        _fixture.Journal.Where(entry => entry.StartsWith("delete", StringComparison.Ordinal)).ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-3/S1")]
    public async Task Handle_RetryAfterALostCommitAnswer_ReturnsTheSavedEditAndKeepsTheNewBlobs()
    {
        var first = ManageListingFixture.StoredListing(photos: 1);
        var second = ManageListingFixture.StoredListing(photos: 1);
        typeof(Listing).GetProperty(nameof(Listing.Version))!.SetValue(second, new byte[] { 0, 0, 0, 0, 0, 0, 7, 210 });
        _fixture.WithRow(first).WithLostCommitAnswer(first, second).WithChecksPassing().WithDeletes().WithNewIds(_new1);
        var after = ManageListingFixture.RowOf(first) with { Photos = [new PhotoRef(first.Photos[0].Id, 0), new PhotoRef(_new1, 1)] };
        _fixture.Queries.SetupSequence(q => q.GetPublicAsync(ListingBuilder.ListingId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(ManageListingFixture.RowOf(first))
            .ReturnsAsync(after);
        _fixture.Queries.Setup(q => q.GetAuthorOnlyAsync(ListingBuilder.ListingId, ListingBuilder.AuthorId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(RowBuilder.AuthorOnly());

        var result = await Run(ManageListingFixture.Edit(newPhotos: 1));

        result.Status.ShouldBe(ResultStatus.Ok);
        result.Value.Photos.Select(photo => photo.Id).ShouldContain(_new1);
        _fixture.Transactions.ShouldBe(2);
        _fixture.Journal.Where(entry => entry.StartsWith("delete", StringComparison.Ordinal)).ShouldBeEmpty();
    }

    [Fact]
    public async Task Handle_StaleVersionAndTheNewPhotosAreNotStored_Is409AndDeletesThem()
    {
        var stored = ManageListingFixture.StoredListing(photos: 1);
        _fixture.WithRow(stored).WithTransaction(stored).WithChecksPassing().WithDeletes().WithNewIds(_new1);
        _fixture.Queries.SetupSequence(q => q.GetPublicAsync(ListingBuilder.ListingId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(ManageListingFixture.RowOf(stored))
            .ReturnsAsync(ManageListingFixture.RowOf(stored));

        var result = await Run(ManageListingFixture.Edit(newPhotos: 1, version: [1, 2, 3]));

        result.Status.ShouldBe(ResultStatus.Conflict);
        result.Code.ShouldBe(DomainErrorCodes.ListingModified);
        _fixture.Journal.ShouldContain($"delete:{_new1}");
    }

    [Fact]
    public async Task Handle_StaleVersionAndTheCheckFails_LeavesTheBlobs()
    {
        var stored = ManageListingFixture.StoredListing(photos: 1);
        _fixture.WithRow(stored).WithTransaction(stored).WithChecksPassing().WithDeletes().WithNewIds(_new1);
        _fixture.Queries.SetupSequence(q => q.GetPublicAsync(ListingBuilder.ListingId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(ManageListingFixture.RowOf(stored))
            .ThrowsAsync(new TimeoutException("db"));

        var result = await Run(ManageListingFixture.Edit(newPhotos: 1, version: [1, 2, 3]));

        result.Status.ShouldBe(ResultStatus.Unavailable);
        _fixture.Journal.Where(entry => entry.StartsWith("delete", StringComparison.Ordinal)).ShouldBeEmpty();
    }

    [Fact]
    public async Task Handle_FailedSaveAndTheNewPhotosAreNotStored_DeletesThem()
    {
        var stored = ManageListingFixture.StoredListing(photos: 1);
        _fixture.WithRow(stored).WithTransaction(stored, saveFailure: new TimeoutException("db")).WithChecksPassing().WithDeletes().WithNewIds(_new1);

        var result = await Run(ManageListingFixture.Edit(newPhotos: 1));

        result.Status.ShouldBe(ResultStatus.Unavailable);
        _fixture.Journal.ShouldContain($"delete:{_new1}");
    }

    [Fact]
    public async Task Handle_FailedSaveAndTheCheckFailsToo_LeavesTheBlobs()
    {
        var stored = ManageListingFixture.StoredListing(photos: 1);
        _fixture.WithRow(stored).WithTransaction(stored, saveFailure: new TimeoutException("db")).WithChecksPassing().WithDeletes().WithNewIds(_new1);
        _fixture.Queries.SetupSequence(q => q.GetPublicAsync(ListingBuilder.ListingId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(ManageListingFixture.RowOf(stored))
            .ThrowsAsync(new TimeoutException("db"));

        var result = await Run(ManageListingFixture.Edit(newPhotos: 1));

        result.Status.ShouldBe(ResultStatus.Unavailable);
        _fixture.Journal.Where(entry => entry.StartsWith("delete", StringComparison.Ordinal)).ShouldBeEmpty();
    }

    [Fact]
    public async Task Handle_PreCheckReadFails_Is503()
    {
        _fixture.Queries.Setup(q => q.GetPublicAsync(ListingBuilder.ListingId, It.IsAny<CancellationToken>())).ThrowsAsync(new TimeoutException("db"));

        var result = await Run(ManageListingFixture.Edit());

        result.Status.ShouldBe(ResultStatus.Unavailable);
        result.Code.ShouldBe(ResultCodes.DatabaseUnavailable);
    }

    [Fact]
    public async Task Handle_CancelledWhileSaving_CleansUpTheNewBlobsAndRethrows()
    {
        var stored = ManageListingFixture.StoredListing(photos: 1);
        _fixture.WithRow(stored).WithTransaction(stored, saveFailure: new OperationCanceledException()).WithChecksPassing().WithDeletes().WithNewIds(_new1);

        await Should.ThrowAsync<OperationCanceledException>(() => Run(ManageListingFixture.Edit(newPhotos: 1)));

        _fixture.Journal.ShouldContain($"delete:{_new1}");
    }

    [Fact]
    public async Task Handle_CleanupOfRemovedBlobsFails_StillSucceedsAndLogsTheIdsAndTheTypeOnly()
    {
        var stored = ManageListingFixture.StoredListing(photos: 2);
        var removed = stored.Photos[0].Id;
        _fixture.WithRow(stored).WithTransaction(stored);
        _fixture.Store.Setup(s => s.DeleteAsync(It.IsAny<Guid>(), removed, It.IsAny<CancellationToken>())).ThrowsAsync(new PhotoStoreUnavailableException("blob.core.windows.net secret"));

        var result = await Run(ManageListingFixture.Edit(remove: [removed]));

        result.Status.ShouldBe(ResultStatus.Ok);
        var log = _fixture.EditLogger.Collector.GetSnapshot().Single(r => r.Id.Id == 8201);
        log.Level.ShouldBe(LogLevel.Warning);
        log.Exception.ShouldBeNull();
        log.Message.ShouldNotContain("blob.core.windows.net");
    }

    [Fact]
    public async Task Handle_NullCommand_Throws()
    {
        await Should.ThrowAsync<ArgumentNullException>(() => _fixture.EditHandler().HandleAsync(null!, TestContext.Current.CancellationToken));
    }
}
