using Main.Application.Abstractions;
using Main.Application.Listings.Create;
using Main.Application.Photos;
using Main.Application.Results;
using Main.Domain;
using Main.Domain.Listings;
using Main.UnitTests.TestSupport;
using Microsoft.Extensions.Logging;
using Moq;

namespace Main.UnitTests.Application;

public sealed class CreateListingHandlerTests : IDisposable
{
    private static readonly Guid _photo1 = CreateListingFixture.PhotoId(1);
    private static readonly Guid _photo2 = CreateListingFixture.PhotoId(2);

    private readonly CreateListingFixture _fixture = new();

    public void Dispose() => _fixture.Dispose();

    private Task<OperationResult<Main.Application.Listings.Details.ListingDetailsView>> Run(CreateListingCommand command) =>
        _fixture.Handler().HandleAsync(command, TestContext.Current.CancellationToken);

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S1")]
    [Trait("AC", "FEAT-005/BR-12")]
    public async Task Handle_FoundWithTwoPhotos_UploadsFourBlobsWritesOneOutboxRowAndReturnsTheAuthorView()
    {
        _fixture.WithQuota().WithIds(2).WithProcessedPhotos().WithUploads().WithTransaction();

        var result = await Run(CreateListingFixture.Command(ListingType.Found, photos: 2));

        result.Status.ShouldBe(ResultStatus.Created);
        var view = result.Value;
        view.Id.ShouldBe(CreateListingFixture.ListingId);
        view.Status.ShouldBe(ListingStatus.Active);
        view.Title.ShouldBe("Found cat - Antakalnis");
        view.IsAuthor.ShouldBeTrue();
        view.AuthorOnly.ShouldNotBeNull().ExactLatitude.ShouldBe(54.7234);
        view.Photos.Select(photo => photo.Id).ShouldBe([_photo1, _photo2]);

        foreach (var photo in new[] { _photo1, _photo2 })
        {
            _fixture.Store.Verify(s => s.UploadAsync(CreateListingFixture.ListingId, photo, PhotoSize.Full, It.Is<ReadOnlyMemory<byte>>(m => m.Length == 300), It.IsAny<CancellationToken>()), Times.Once);
            _fixture.Store.Verify(s => s.UploadAsync(CreateListingFixture.ListingId, photo, PhotoSize.Thumb, It.Is<ReadOnlyMemory<byte>>(m => m.Length == 30), It.IsAny<CancellationToken>()), Times.Once);
        }

        _fixture.Store.Verify(s => s.UploadAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<PhotoSize>(), It.IsAny<ReadOnlyMemory<byte>>(), It.IsAny<CancellationToken>()), Times.Exactly(4));
        _fixture.OutboxRows.ShouldBe([CreateListingFixture.ListingId]);
        _fixture.Added.ShouldHaveSingleItem().Photos.Count.ShouldBe(2);
        _fixture.Commits.ShouldBe(1);
        _fixture.Store.Verify(s => s.DeleteAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S1")]
    [Trait("AC", "FEAT-005/BR-6")]
    public async Task Handle_TakesTheAuthorEmailFromTheCommandAndSavesInOneTransactionUnderTheLock()
    {
        _fixture.WithQuota().WithIds(1).WithProcessedPhotos().WithUploads().WithTransaction();

        await Run(CreateListingFixture.Command(photos: 1, email: "token.email@example.com"));

        _fixture.Authors.Verify(a => a.UpsertAsync(ListingBuilder.AuthorId, "token.email@example.com", ListingBuilder.Now, It.IsAny<CancellationToken>()), Times.Once);
        _fixture.UnitOfWork.Verify(u => u.AcquireUserQuotaLockAsync(ListingBuilder.AuthorId, It.IsAny<CancellationToken>()), Times.Once);
        _fixture.UnitOfWork.Verify(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
        _fixture.Transactions.ShouldBe(1);
        _fixture.Added.Single().AuthorId.ShouldBe(ListingBuilder.AuthorId);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S2")]
    public async Task Handle_LostWithoutPhotos_NeverTouchesTheImageProcessorOrTheStore()
    {
        _fixture.WithQuota().WithIds(0).WithTransaction();

        var result = await Run(CreateListingFixture.Command(ListingType.Lost, photos: 0));

        result.Status.ShouldBe(ResultStatus.Created);
        result.Value.Photos.ShouldBeEmpty();
        result.Value.Type.ShouldBe(ListingType.Lost);
        _fixture.Images.VerifyNoOtherCalls();
        _fixture.Store.VerifyNoOtherCalls();

        // A listing without photos still tells the AI service that it exists (one state-document row, no photo list entries).
        _fixture.OutboxRows.ShouldBe([CreateListingFixture.ListingId]);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S3")]
    public async Task Handle_FoundWithoutPhotos_IsInvalidAndNothingIsCalled()
    {
        var result = await Run(CreateListingFixture.Command(ListingType.Found, photos: 0));

        result.Status.ShouldBe(ResultStatus.Invalid);
        result.Errors["photos"].ShouldBe([DomainErrorCodes.PhotosFoundNeedsOne]);
        _fixture.Quota.VerifyNoOtherCalls();
        _fixture.Images.VerifyNoOtherCalls();
        _fixture.Store.VerifyNoOtherCalls();
        _fixture.UnitOfWork.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S5")]
    public async Task Handle_InvalidFields_AreAllReportedWithCodesAndNothingIsCalled()
    {
        var command = CreateListingFixture.Command(photos: 1) with { RadiusMetres = 5, Description = new string('a', 2001), OccurredOn = new DateOnly(2027, 1, 1) };

        var result = await Run(command);

        result.Status.ShouldBe(ResultStatus.Invalid);
        result.Errors["radiusMetres"].ShouldBe([DomainErrorCodes.RadiusOutOfRange]);
        result.Errors["description"].ShouldBe([DomainErrorCodes.DescriptionTooLong]);
        result.Errors["occurredOn"].ShouldBe([CreateListingValidator.OccurredOnInFuture]);
        _fixture.Quota.VerifyNoOtherCalls();
        _fixture.Images.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S4")]
    public async Task Handle_PhotoRejected_IsInvalidWithThePhotoIndexAndNothingIsUploaded()
    {
        _fixture.WithQuota();
        _fixture.Images.SetupSequence(i => i.ProcessAsync(It.IsAny<Stream>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ProcessedImage(new byte[300], new byte[30], 1600, 1200))
            .ReturnsAsync(new RejectedImage(PhotoErrorCodes.UnsupportedType));

        var result = await Run(CreateListingFixture.Command(photos: 2));

        result.Status.ShouldBe(ResultStatus.Invalid);
        result.Errors.Keys.ShouldBe(["photos[1]"]);
        result.Errors["photos[1]"].ShouldBe([PhotoErrorCodes.UnsupportedType]);
        _fixture.Store.VerifyNoOtherCalls();
        _fixture.UnitOfWork.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S4")]
    public async Task Handle_SeveralRejectedPhotos_AreAllReported()
    {
        _fixture.WithQuota();
        _fixture.Images.SetupSequence(i => i.ProcessAsync(It.IsAny<Stream>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new RejectedImage(PhotoErrorCodes.InvalidImage))
            .ReturnsAsync(new ProcessedImage(new byte[300], new byte[30], 1600, 1200))
            .ReturnsAsync(new RejectedImage(PhotoErrorCodes.TooLarge));

        var result = await Run(CreateListingFixture.Command(photos: 3));

        result.Errors.Keys.ShouldBe(["photos[0]", "photos[2]"]);
        result.Errors["photos[0]"].ShouldBe([PhotoErrorCodes.InvalidImage]);
        result.Errors["photos[2]"].ShouldBe([PhotoErrorCodes.TooLarge]);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S4")]
    [Trait("AC", "FEAT-005/US-8/S2")]
    public async Task Handle_PhotoLargerThanFiveMegabytes_IsRejectedBeforeAnythingIsProcessed()
    {
        var command = CreateListingFixture.Command(photos: 1) with { Photos = [CreateListingFixture.Upload(5 * 1024 * 1024 + 1)] };

        var result = await Run(command);

        result.Errors["photos[0]"].ShouldBe([PhotoErrorCodes.TooLarge]);
        _fixture.Images.VerifyNoOtherCalls();
        _fixture.Quota.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S7")]
    [Trait("AC", "FEAT-005/BR-9")]
    public async Task Handle_DailyCapAtThePreCheck_IsTooManyWithRetryAfterAndNoPhotoIsProcessed()
    {
        var oldest = ListingBuilder.Now.AddHours(-20);
        _fixture.WithQuota(createdInWindow: 5, oldest: oldest);

        var result = await Run(CreateListingFixture.Command(photos: 2));

        result.Status.ShouldBe(ResultStatus.TooManyRequests);
        result.Code.ShouldBe(ResultCodes.DailyListingLimit);
        result.RetryAfter.ShouldBe(TimeSpan.FromHours(4));
        _fixture.Images.VerifyNoOtherCalls();
        _fixture.Store.VerifyNoOtherCalls();
        _fixture.UnitOfWork.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S7")]
    public async Task Handle_QuotaWindow_IsTheLastTwentyFourHours()
    {
        DateTimeOffset? asked = null;
        _fixture.Quota.Setup(q => q.GetAsync(ListingBuilder.AuthorId, It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .Callback<Guid, DateTimeOffset, CancellationToken>((_, since, _) => asked = since)
            .ReturnsAsync(new ListingQuota(5, ListingBuilder.Now.AddHours(-1), 0));

        await Run(CreateListingFixture.Command(photos: 0, type: ListingType.Lost));

        asked.ShouldBe(ListingBuilder.Now.AddHours(-24));
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S7")]
    public async Task Handle_DailyCapWithAnOldestEntryAboutToLeaveTheWindow_WaitsAtLeastOneSecond()
    {
        _fixture.WithQuota(createdInWindow: 5, oldest: ListingBuilder.Now.AddHours(-24).AddMilliseconds(-5));

        var result = await Run(CreateListingFixture.Command(ListingType.Lost, photos: 0));

        result.RetryAfter.ShouldBe(TimeSpan.FromSeconds(1));
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-8/S1")]
    public async Task Handle_ActiveCapAtThePreCheck_IsAConflictAndNothingIsProcessed()
    {
        _fixture.WithQuota(createdInWindow: 1, active: 20);

        var result = await Run(CreateListingFixture.Command(photos: 1));

        result.Status.ShouldBe(ResultStatus.Conflict);
        result.Code.ShouldBe(ResultCodes.ActiveListingLimit);
        _fixture.Images.VerifyNoOtherCalls();
        _fixture.Store.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-8/S1")]
    public async Task Handle_NineteenActiveListings_StillAllowsAnotherOne()
    {
        _fixture.WithQuota(createdInWindow: 4, oldest: ListingBuilder.Now.AddHours(-2), active: 19).WithIds(0).WithTransaction();

        var result = await Run(CreateListingFixture.Command(ListingType.Lost, photos: 0));

        result.Status.ShouldBe(ResultStatus.Created);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S7")]
    public async Task Handle_CapReachedOnlyUnderTheLock_IsTooManyAndTheUploadedBlobsAreDeleted()
    {
        // The cheap look sees room, a parallel request fills the last slot, the check under the lock sees the cap.
        _fixture.Quota.SetupSequence(q => q.GetAsync(ListingBuilder.AuthorId, It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ListingQuota(4, ListingBuilder.Now.AddHours(-3), 4))
            .ReturnsAsync(new ListingQuota(5, ListingBuilder.Now.AddHours(-3), 5));
        _fixture.WithIds(2).WithProcessedPhotos().WithUploads().WithDeletes().WithTransaction();

        var result = await Run(CreateListingFixture.Command(photos: 2));

        result.Status.ShouldBe(ResultStatus.TooManyRequests);
        result.Code.ShouldBe(ResultCodes.DailyListingLimit);
        result.RetryAfter.ShouldBe(TimeSpan.FromHours(21));
        _fixture.Commits.ShouldBe(0);
        _fixture.Added.ShouldBeEmpty();
        _fixture.Store.Verify(s => s.DeleteAsync(CreateListingFixture.ListingId, _photo1, It.IsAny<CancellationToken>()), Times.Once);
        _fixture.Store.Verify(s => s.DeleteAsync(CreateListingFixture.ListingId, _photo2, It.IsAny<CancellationToken>()), Times.Once);
        _fixture.UnitOfWork.Verify(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-8/S1")]
    public async Task Handle_ActiveCapReachedOnlyUnderTheLock_IsAConflictWithCleanup()
    {
        _fixture.Quota.SetupSequence(q => q.GetAsync(ListingBuilder.AuthorId, It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ListingQuota(1, ListingBuilder.Now.AddHours(-3), 19))
            .ReturnsAsync(new ListingQuota(2, ListingBuilder.Now.AddHours(-3), 20));
        _fixture.WithIds(1).WithProcessedPhotos().WithUploads().WithDeletes().WithTransaction();

        var result = await Run(CreateListingFixture.Command(photos: 1));

        result.Status.ShouldBe(ResultStatus.Conflict);
        result.Code.ShouldBe(ResultCodes.ActiveListingLimit);
        _fixture.Store.Verify(s => s.DeleteAsync(CreateListingFixture.ListingId, _photo1, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S7")]
    public async Task Handle_LockTimeout_IsAConflictTryAgainWithCleanupAndNoRows()
    {
        _fixture.WithQuota().WithIds(1).WithProcessedPhotos().WithUploads().WithDeletes().WithTransaction(lockGranted: false);

        var result = await Run(CreateListingFixture.Command(photos: 1));

        result.Status.ShouldBe(ResultStatus.Conflict);
        result.Code.ShouldBe(ResultCodes.TryAgain);
        _fixture.Store.Verify(s => s.DeleteAsync(CreateListingFixture.ListingId, _photo1, It.IsAny<CancellationToken>()), Times.Once);
        _fixture.Added.ShouldBeEmpty();
        _fixture.Authors.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S1")]
    public async Task Handle_DatabaseFailure_IsUnavailableWithCleanupAndTheCauseIsLoggedWithoutPersonalData()
    {
        _fixture.WithQuota().WithIds(2).WithProcessedPhotos().WithUploads().WithDeletes()
            .WithTransaction(saveFailure: new InvalidOperationException("server=db.internal; user anna@example.com"));

        var result = await Run(CreateListingFixture.Command(photos: 2, email: "anna@example.com"));

        result.Status.ShouldBe(ResultStatus.Unavailable);
        result.Code.ShouldBe(ResultCodes.DatabaseUnavailable);
        _fixture.Store.Verify(s => s.DeleteAsync(CreateListingFixture.ListingId, It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Exactly(2));
        var log = _fixture.Logger.Collector.GetSnapshot().Single(record => record.Id.Id == 8202);
        log.Level.ShouldBe(LogLevel.Error);
        log.Message.ShouldNotContain("anna@example.com");
        log.Message.ShouldNotContain("db.internal");
        log.Exception.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S1")]
    public async Task Handle_CommitAnswerLostButListingSaved_ReturnsTheCreatedListingAndKeepsThePhotos()
    {
        _fixture.WithQuota().WithIds(2).WithProcessedPhotos().WithUploads().WithDeletes()
            .WithTransaction(saveFailure: new TimeoutException("connection lost"));
        _fixture.ListingStored = true;

        var result = await Run(CreateListingFixture.Command(photos: 2));

        result.Status.ShouldBe(ResultStatus.Created);
        result.Value.Id.ShouldBe(CreateListingFixture.ListingId);
        result.Value.Photos.Count.ShouldBe(2);
        _fixture.Store.Verify(s => s.DeleteAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S1")]
    public async Task Handle_FailedSaveAndTheListingIsNotThere_DeletesThePhotos()
    {
        _fixture.WithQuota().WithIds(1).WithProcessedPhotos().WithUploads().WithDeletes()
            .WithTransaction(saveFailure: new TimeoutException("db"));
        _fixture.ListingStored = false;

        var result = await Run(CreateListingFixture.Command(photos: 1));

        result.Status.ShouldBe(ResultStatus.Unavailable);
        _fixture.Store.Verify(s => s.DeleteAsync(CreateListingFixture.ListingId, _photo1, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S1")]
    public async Task Handle_FailedSaveAndTheExistenceCheckFailsToo_LeavesThePhotosAndIsUnavailable()
    {
        _fixture.WithQuota().WithIds(1).WithProcessedPhotos().WithUploads()
            .WithTransaction(saveFailure: new TimeoutException("db"));
        _fixture.ListingStored = null;

        var result = await Run(CreateListingFixture.Command(photos: 1));

        result.Status.ShouldBe(ResultStatus.Unavailable);
        result.Code.ShouldBe(ResultCodes.DatabaseUnavailable);
        _fixture.Store.Verify(s => s.DeleteAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
        _fixture.Logger.Collector.GetSnapshot().Where(r => r.Id.Id == 8202).ShouldAllBe(r => r.Exception == null && !r.Message.Contains("db.internal"));
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S1")]
    public async Task Handle_TransientFaultOnTheFirstAttempt_RunsTheOperationAgainOnceAndCreatesOneListing()
    {
        _fixture.WithQuota().WithIds(2).WithProcessedPhotos().WithUploads().WithDeletes().WithRetryingTransaction();

        var result = await Run(CreateListingFixture.Command(photos: 2));

        result.Status.ShouldBe(ResultStatus.Created);
        _fixture.Transactions.ShouldBe(2);
        _fixture.Commits.ShouldBe(1);
        _fixture.Added.ShouldHaveSingleItem();
        _fixture.OutboxRows.ShouldBe([CreateListingFixture.ListingId]);
        _fixture.Store.Verify(s => s.DeleteAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
        _fixture.Store.Verify(s => s.UploadAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<PhotoSize>(), It.IsAny<ReadOnlyMemory<byte>>(), It.IsAny<CancellationToken>()), Times.Exactly(4));
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S4")]
    public async Task Handle_BadLastPhoto_IsFoundByTheHeaderCheckBeforeAnyPhotoIsDecoded()
    {
        _fixture.WithQuota();
        _fixture.Images.SetupSequence(i => i.CheckAsync(It.IsAny<Stream>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((RejectedImage?)null).ReturnsAsync((RejectedImage?)null).ReturnsAsync((RejectedImage?)null).ReturnsAsync((RejectedImage?)null)
            .ReturnsAsync(new RejectedImage(PhotoErrorCodes.InvalidImage));

        var result = await Run(CreateListingFixture.Command(photos: 5));

        result.Status.ShouldBe(ResultStatus.Invalid);
        result.Errors.ShouldContainKey("photos[4]");
        result.Errors.Count.ShouldBe(1);
        _fixture.Images.Verify(i => i.CheckAsync(It.IsAny<Stream>(), It.IsAny<CancellationToken>()), Times.Exactly(5));
        _fixture.Images.Verify(i => i.ProcessAsync(It.IsAny<Stream>(), It.IsAny<CancellationToken>()), Times.Never);
        _fixture.Store.Verify(s => s.UploadAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<PhotoSize>(), It.IsAny<ReadOnlyMemory<byte>>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S4")]
    public async Task Handle_DecoderBusy_Is503WithTheBusyCodeAndNothingIsUploadedOrSaved()
    {
        _fixture.WithQuota().WithIds(1);
        _fixture.Images.Setup(i => i.ProcessAsync(It.IsAny<Stream>(), It.IsAny<CancellationToken>())).ThrowsAsync(new ImageProcessingBusyException());

        var result = await Run(CreateListingFixture.Command(photos: 1));

        result.Status.ShouldBe(ResultStatus.Unavailable);
        result.Code.ShouldBe(ResultCodes.ImageProcessingBusy);
        _fixture.Store.Verify(s => s.UploadAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<PhotoSize>(), It.IsAny<ReadOnlyMemory<byte>>(), It.IsAny<CancellationToken>()), Times.Never);
        _fixture.UnitOfWork.Verify(u => u.RunAsync(It.IsAny<Func<CancellationToken, Task<bool>>>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S1")]
    public async Task Handle_CleanupFails_LogsTheBlobAndStillReturnsTheOriginalResult()
    {
        _fixture.WithQuota().WithIds(1).WithProcessedPhotos().WithUploads().WithTransaction(lockGranted: false);
        _fixture.Store.Setup(s => s.DeleteAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new PhotoStoreUnavailableException());

        var result = await Run(CreateListingFixture.Command(photos: 1));

        result.Status.ShouldBe(ResultStatus.Conflict);
        result.Code.ShouldBe(ResultCodes.TryAgain);
        var log = _fixture.Logger.Collector.GetSnapshot().Single(record => record.Id.Id == 8201);
        log.Level.ShouldBe(LogLevel.Warning);
        log.Message.ShouldContain(CreateListingFixture.ListingId.ToString());
        log.Message.ShouldContain(_photo1.ToString());
        log.Exception.ShouldBeNull();
        log.Message.ShouldContain("PhotoStoreUnavailableException");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S1")]
    public async Task Handle_UploadFails_IsUnavailableAndDeletesWhatWasStartedIncludingThePhotoThatFailed()
    {
        _fixture.WithQuota().WithIds(2).WithProcessedPhotos().WithDeletes();
        _fixture.Store.Setup(s => s.UploadAsync(CreateListingFixture.ListingId, _photo1, It.IsAny<PhotoSize>(), It.IsAny<ReadOnlyMemory<byte>>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        _fixture.Store.Setup(s => s.UploadAsync(CreateListingFixture.ListingId, _photo2, PhotoSize.Full, It.IsAny<ReadOnlyMemory<byte>>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new PhotoStoreUnavailableException());

        var result = await Run(CreateListingFixture.Command(photos: 2));

        result.Status.ShouldBe(ResultStatus.Unavailable);
        result.Code.ShouldBe(ResultCodes.PhotoStoreUnavailable);
        _fixture.Store.Verify(s => s.DeleteAsync(CreateListingFixture.ListingId, _photo1, It.IsAny<CancellationToken>()), Times.Once);
        _fixture.Store.Verify(s => s.DeleteAsync(CreateListingFixture.ListingId, _photo2, It.IsAny<CancellationToken>()), Times.Once);
        _fixture.UnitOfWork.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S1")]
    public async Task Handle_UploadNameTaken_IsAlsoUnavailableWithCleanup()
    {
        _fixture.WithQuota().WithIds(1).WithProcessedPhotos().WithDeletes();
        _fixture.Store.Setup(s => s.UploadAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<PhotoSize>(), It.IsAny<ReadOnlyMemory<byte>>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new PhotoStoreConflictException());

        var result = await Run(CreateListingFixture.Command(photos: 1));

        result.Code.ShouldBe(ResultCodes.PhotoStoreUnavailable);
        _fixture.Store.Verify(s => s.DeleteAsync(CreateListingFixture.ListingId, _photo1, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Handle_QuotaCounterFailsAtThePreCheck_IsUnavailableAndNothingIsProcessed()
    {
        _fixture.Quota.Setup(q => q.GetAsync(It.IsAny<Guid>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new TimeoutException("db.internal"));

        var result = await Run(CreateListingFixture.Command(photos: 1));

        result.Status.ShouldBe(ResultStatus.Unavailable);
        result.Code.ShouldBe(ResultCodes.DatabaseUnavailable);
        _fixture.Images.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Handle_CancelledWhileSaving_CleansUpAndRethrows()
    {
        using var cancellation = new CancellationTokenSource();
        _fixture.WithQuota().WithIds(1).WithProcessedPhotos().WithUploads().WithDeletes();
        _fixture.UnitOfWork.Setup(u => u.RunAsync(It.IsAny<Func<CancellationToken, Task<bool>>>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new OperationCanceledException(cancellation.Token));

        await Should.ThrowAsync<OperationCanceledException>(() => _fixture.Handler().HandleAsync(CreateListingFixture.Command(photos: 1), cancellation.Token));

        _fixture.Store.Verify(s => s.DeleteAsync(CreateListingFixture.ListingId, _photo1, CancellationToken.None), Times.Once);
    }

    [Fact]
    public async Task Handle_CancelledWhileUploading_CleansUpAndRethrows()
    {
        using var cancellation = new CancellationTokenSource();
        _fixture.WithQuota().WithIds(1).WithProcessedPhotos().WithDeletes();
        _fixture.Store.Setup(s => s.UploadAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<PhotoSize>(), It.IsAny<ReadOnlyMemory<byte>>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new OperationCanceledException(cancellation.Token));

        await Should.ThrowAsync<OperationCanceledException>(() => _fixture.Handler().HandleAsync(CreateListingFixture.Command(photos: 1), cancellation.Token));

        _fixture.Store.Verify(s => s.DeleteAsync(CreateListingFixture.ListingId, _photo1, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S1")]
    public async Task Handle_Success_IsCountedAndLoggedWithIdsOnly()
    {
        _fixture.WithQuota().WithIds(1).WithProcessedPhotos().WithUploads().WithTransaction();
        using var created = new Microsoft.Extensions.Diagnostics.Metrics.Testing.MetricCollector<long>(_fixture.Meters, "AIAnimalFind.Main", "main.listings.created");

        await Run(CreateListingFixture.Command(photos: 1, email: "anna@example.com"));

        var measurement = created.GetMeasurementSnapshot().ShouldHaveSingleItem();
        measurement.Value.ShouldBe(1);
        measurement.Tags["type"].ShouldBe("Found");
        var log = _fixture.Logger.Collector.GetSnapshot().Single(record => record.Id.Id == 8101);
        log.Message.ShouldContain(CreateListingFixture.ListingId.ToString());
        log.Message.ShouldContain(ListingBuilder.AuthorId.ToString());
        log.Message.ShouldNotContain("anna@example.com");
        log.Message.ShouldNotContain("Antakalnis");
        log.Message.ShouldNotContain("54.72");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S4")]
    public async Task Handle_RejectedPhoto_IsCountedAndLoggedWithoutFileName()
    {
        _fixture.WithQuota();
        _fixture.Images.Setup(i => i.ProcessAsync(It.IsAny<Stream>(), It.IsAny<CancellationToken>())).ReturnsAsync(new RejectedImage(PhotoErrorCodes.InvalidImage));
        using var rejected = new Microsoft.Extensions.Diagnostics.Metrics.Testing.MetricCollector<long>(_fixture.Meters, "AIAnimalFind.Main", "main.photos.rejected");

        await Run(CreateListingFixture.Command(photos: 1));

        rejected.GetMeasurementSnapshot().ShouldHaveSingleItem().Tags["reason"].ShouldBe(PhotoErrorCodes.InvalidImage);
        var log = _fixture.Logger.Collector.GetSnapshot().Single(record => record.Id.Id == 8102);
        log.Message.ShouldBe($"Photo rejected: {PhotoErrorCodes.InvalidImage}, 2000000 bytes.");
    }

    [Fact]
    public void EvaluateCaps_NothingReached_IsNull()
    {
        CreateListingHandler.EvaluateCaps(new ListingQuota(4, ListingBuilder.Now, 19), new Main.Application.Listings.ListingsOptions(), ListingBuilder.Now).ShouldBeNull();
    }

    [Fact]
    public async Task Handle_NullCommand_Throws()
    {
        await Should.ThrowAsync<ArgumentNullException>(() => _fixture.Handler().HandleAsync(null!, TestContext.Current.CancellationToken));
    }
}
