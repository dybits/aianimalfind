using Main.Application.Abstractions;
using Main.Application.Listings;
using Main.Application.Listings.Close;
using Main.Application.Listings.Contact;
using Main.Application.Listings.Delete;
using Main.Application.Listings.Reopen;
using Main.Application.Results;
using Main.Domain;
using Main.Domain.Listings;
using Main.UnitTests.TestSupport;
using Microsoft.Extensions.Logging.Testing;
using Moq;

namespace Main.UnitTests.Application;

/// <summary>Close, reopen, delete and the contact read (US-2, US-3, US-8/S1).</summary>
public sealed class ManageHandlersTests : IDisposable
{
    private static readonly Guid _stranger = Guid.Parse("99999999-9999-9999-9999-999999999999");

    private readonly ManageListingFixture _fixture = new();

    public void Dispose() => _fixture.Dispose();

    private static Listing Closed()
    {
        var listing = ManageListingFixture.StoredListing(photos: 2);
        listing.Close(CloseReason.Reunited, ListingBuilder.Now);
        return listing;
    }

    private CloseListingHandler Close(FakeLogger<CloseListingHandler>? logger = null) => new(
        new CloseListingValidator(),
        _fixture.UnitOfWork.Object,
        _fixture.Listings.Object,
        _fixture.Outbox.Object,
        _fixture.Signal.Object,
        _fixture.FanOut(),
        _fixture.Time,
        logger ?? new FakeLogger<CloseListingHandler>());

    private ReopenListingHandler Reopen(FakeLogger<ReopenListingHandler>? logger = null) => new(
        _fixture.UnitOfWork.Object,
        _fixture.Listings.Object,
        _fixture.Quota.Object,
        _fixture.Outbox.Object,
        _fixture.Signal.Object,
        _fixture.Time,
        Microsoft.Extensions.Options.Options.Create(_fixture.Options),
        logger ?? new FakeLogger<ReopenListingHandler>());

    private DeleteListingHandler Delete(FakeLogger<DeleteListingHandler>? logger = null) => new(
        _fixture.UnitOfWork.Object,
        _fixture.Listings.Object,
        _fixture.Store.Object,
        _fixture.Outbox.Object,
        _fixture.Signal.Object,
        _fixture.FanOut(),
        _fixture.Time,
        logger ?? new FakeLogger<DeleteListingHandler>());

    private static CloseListingCommand CloseCommand(Guid? user = null, CloseReason reason = CloseReason.Reunited) =>
        new(user ?? ListingBuilder.AuthorId, ListingBuilder.ListingId, reason);

    // ---- close ----

    [Fact]
    [Trait("AC", "FEAT-005/US-3/S2")]
    public async Task Close_OwnActiveListing_IsClosedWithTheReason()
    {
        var stored = ManageListingFixture.StoredListing();
        _fixture.WithTransaction(stored);
        var logger = new FakeLogger<CloseListingHandler>();

        var result = await Close(logger).HandleAsync(CloseCommand(reason: CloseReason.FoundElsewhere), TestContext.Current.CancellationToken);

        result.Status.ShouldBe(ResultStatus.Ok);
        result.Value.Status.ShouldBe(ListingStatus.Closed);
        result.Value.AuthorOnly!.CloseReason.ShouldBe(CloseReason.FoundElsewhere);
        result.Value.AuthorOnly.ClosedAt.ShouldBe(ListingBuilder.Now);
        _fixture.Commits.ShouldBe(1);
        logger.Collector.GetSnapshot().Single(r => r.Id.Id == 8103).Message.ShouldContain("closed");
        _fixture.Store.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-3/S5")]
    public async Task Close_SomeoneElsesUnknownOrDeletedListing_Is404AndNothingIsSaved()
    {
        var foreign = ManageListingFixture.StoredListing(authorId: _stranger);
        _fixture.WithTransaction(foreign);
        (await Close().HandleAsync(CloseCommand(), TestContext.Current.CancellationToken)).Status.ShouldBe(ResultStatus.NotFound);
        foreign.Status.ShouldBe(ListingStatus.Active);

        _fixture.Listings.Setup(l => l.GetForUpdateAsync(ListingBuilder.ListingId, It.IsAny<CancellationToken>())).ReturnsAsync((Listing?)null);
        (await Close().HandleAsync(CloseCommand(), TestContext.Current.CancellationToken)).Status.ShouldBe(ResultStatus.NotFound);

        var deleted = ManageListingFixture.StoredListing();
        deleted.Delete(ListingBuilder.Now);
        _fixture.Listings.Setup(l => l.GetForUpdateAsync(ListingBuilder.ListingId, It.IsAny<CancellationToken>())).ReturnsAsync(deleted);
        (await Close().HandleAsync(CloseCommand(), TestContext.Current.CancellationToken)).Status.ShouldBe(ResultStatus.NotFound);
        _fixture.Journal.ShouldNotContain("save");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-3/S2")]
    public async Task Close_AlreadyClosedListing_Is409NotActive()
    {
        _fixture.WithTransaction(Closed());

        var result = await Close().HandleAsync(CloseCommand(), TestContext.Current.CancellationToken);

        result.Status.ShouldBe(ResultStatus.Conflict);
        result.Code.ShouldBe(DomainErrorCodes.ListingNotActive);
        _fixture.Journal.ShouldNotContain("save");
    }

    [Fact]
    public async Task Close_UnknownReason_Is400AndNothingIsCalled()
    {
        var result = await Close().HandleAsync(CloseCommand(reason: (CloseReason)42), TestContext.Current.CancellationToken);

        result.Status.ShouldBe(ResultStatus.Invalid);
        result.Errors["reason"].ShouldBe([DomainErrorCodes.ReasonInvalid]);
        _fixture.UnitOfWork.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Close_ConcurrentChangeAndDatabaseFailure_AreAConflictAndAnOutage()
    {
        var stored = ManageListingFixture.StoredListing();
        _fixture.WithTransaction(stored, saveFailure: new ListingConcurrencyException());
        var conflict = await Close().HandleAsync(CloseCommand(), TestContext.Current.CancellationToken);
        conflict.Code.ShouldBe(DomainErrorCodes.ListingModified);
        _fixture.Listings.Setup(l => l.GetForUpdateAsync(ListingBuilder.ListingId, It.IsAny<CancellationToken>())).ReturnsAsync(ManageListingFixture.StoredListing());

        var logger = new FakeLogger<CloseListingHandler>();
        _fixture.UnitOfWork.Setup(u => u.SaveChangesAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new TimeoutException("db.internal"));
        var outage = await Close(logger).HandleAsync(CloseCommand(), TestContext.Current.CancellationToken);
        outage.Status.ShouldBe(ResultStatus.Unavailable);
        outage.Code.ShouldBe(ResultCodes.DatabaseUnavailable);
        logger.Collector.GetSnapshot().Single(r => r.Id.Id == 8202).Message.ShouldNotContain("db.internal");
    }

    [Fact]
    public async Task Close_NullCommand_Throws()
    {
        await Should.ThrowAsync<ArgumentNullException>(() => Close().HandleAsync(null!, TestContext.Current.CancellationToken));
    }

    // ---- reopen ----

    private void QuotaActive(int active) =>
        _fixture.Quota.Setup(q => q.GetAsync(ListingBuilder.AuthorId, It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ListingQuota(0, null, active));

    private static ReopenListingCommand ReopenCommand(Guid? user = null) => new(user ?? ListingBuilder.AuthorId, ListingBuilder.ListingId);

    [Fact]
    [Trait("AC", "FEAT-005/US-3/S4")]
    public async Task Reopen_OwnClosedListing_IsActiveAgain()
    {
        var stored = Closed();
        _fixture.WithTransaction(stored);
        QuotaActive(3);

        var result = await Reopen().HandleAsync(ReopenCommand(), TestContext.Current.CancellationToken);

        result.Status.ShouldBe(ResultStatus.Ok);
        result.Value.Status.ShouldBe(ListingStatus.Active);
        result.Value.AuthorOnly!.CloseReason.ShouldBeNull();
        _fixture.Commits.ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-8/S1")]
    public async Task Reopen_AtTwentyActiveListings_Is409ActiveListingLimitAndNothingIsSaved()
    {
        _fixture.WithTransaction(Closed());
        QuotaActive(20);

        var result = await Reopen().HandleAsync(ReopenCommand(), TestContext.Current.CancellationToken);

        result.Status.ShouldBe(ResultStatus.Conflict);
        result.Code.ShouldBe(ResultCodes.ActiveListingLimit);
        _fixture.Journal.ShouldNotContain("save");
        _fixture.Commits.ShouldBe(0);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-8/S1")]
    public async Task Reopen_AtNineteenActiveListings_StillWorks()
    {
        _fixture.WithTransaction(Closed());
        QuotaActive(19);

        (await Reopen().HandleAsync(ReopenCommand(), TestContext.Current.CancellationToken)).Status.ShouldBe(ResultStatus.Ok);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-8/S1")]
    public async Task Reopen_LockTimeout_Is409TryAgainAndTheListingIsNotRead()
    {
        _fixture.WithTransaction(Closed(), lockGranted: false);

        var result = await Reopen().HandleAsync(ReopenCommand(), TestContext.Current.CancellationToken);

        result.Status.ShouldBe(ResultStatus.Conflict);
        result.Code.ShouldBe(ResultCodes.TryAgain);
        _fixture.Listings.Verify(l => l.GetForUpdateAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-3/S6")]
    [InlineData(ListingStatus.Active)]
    [InlineData(ListingStatus.Removed)]
    public async Task Reopen_ActiveOrRemovedListing_Is409NotClosedWhateverTheCapSays(ListingStatus status)
    {
        var stored = ManageListingFixture.StoredListing();
        typeof(Listing).GetProperty(nameof(Listing.Status))!.SetValue(stored, status);
        _fixture.WithTransaction(stored);

        var result = await Reopen().HandleAsync(ReopenCommand(), TestContext.Current.CancellationToken);

        result.Status.ShouldBe(ResultStatus.Conflict);
        result.Code.ShouldBe(DomainErrorCodes.ListingNotClosed);
        stored.Status.ShouldBe(status);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-3/S5")]
    public async Task Reopen_SomeoneElsesAndUnknownListing_Is404()
    {
        _fixture.WithTransaction(null);
        (await Reopen().HandleAsync(ReopenCommand(), TestContext.Current.CancellationToken)).Status.ShouldBe(ResultStatus.NotFound);

        var foreign = Closed();
        typeof(Listing).GetProperty(nameof(Listing.AuthorId))!.SetValue(foreign, _stranger);
        _fixture.Listings.Setup(l => l.GetForUpdateAsync(ListingBuilder.ListingId, It.IsAny<CancellationToken>())).ReturnsAsync(foreign);
        (await Reopen().HandleAsync(ReopenCommand(), TestContext.Current.CancellationToken)).Status.ShouldBe(ResultStatus.NotFound);
        foreign.Status.ShouldBe(ListingStatus.Closed);
    }

    [Fact]
    public async Task Reopen_ConcurrentChangeAndOutage()
    {
        _fixture.WithTransaction(Closed(), saveFailure: new ListingConcurrencyException());
        QuotaActive(0);
        (await Reopen().HandleAsync(ReopenCommand(), TestContext.Current.CancellationToken)).Code.ShouldBe(DomainErrorCodes.ListingModified);
        _fixture.Listings.Setup(l => l.GetForUpdateAsync(ListingBuilder.ListingId, It.IsAny<CancellationToken>())).ReturnsAsync(Closed());

        _fixture.UnitOfWork.Setup(u => u.SaveChangesAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new TimeoutException("db"));
        var outage = await Reopen().HandleAsync(ReopenCommand(), TestContext.Current.CancellationToken);
        outage.Code.ShouldBe(ResultCodes.DatabaseUnavailable);
        await Should.ThrowAsync<ArgumentNullException>(() => Reopen().HandleAsync(null!, TestContext.Current.CancellationToken));
    }

    // ---- delete ----

    private static DeleteListingCommand DeleteCommand(Guid? user = null) => new(user ?? ListingBuilder.AuthorId, ListingBuilder.ListingId);

    [Fact]
    [Trait("AC", "FEAT-005/US-3/S5")]
    public async Task Delete_OwnListing_IsSoftDeletedAndAllBlobsAreDeletedAfterTheCommit()
    {
        var stored = ManageListingFixture.StoredListing(photos: 3);
        var photoIds = stored.Photos.Select(photo => photo.Id).ToList();
        _fixture.WithTransaction(stored).WithDeletes();

        var result = await Delete().HandleAsync(DeleteCommand(), TestContext.Current.CancellationToken);

        result.Status.ShouldBe(ResultStatus.Ok);
        stored.IsDeleted.ShouldBeTrue();
        stored.DeletedAt.ShouldBe(ListingBuilder.Now);
        _fixture.Journal.ShouldBe(["save", .. photoIds.Select(id => $"delete:{id}")]);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-3/S5")]
    public async Task Delete_Twice_SecondIs404AndNoBlobIsTouched()
    {
        var stored = ManageListingFixture.StoredListing(photos: 1);
        _fixture.WithTransaction(stored).WithDeletes();
        await Delete().HandleAsync(DeleteCommand(), TestContext.Current.CancellationToken);
        _fixture.Journal.Clear();

        var second = await Delete().HandleAsync(DeleteCommand(), TestContext.Current.CancellationToken);

        second.Status.ShouldBe(ResultStatus.NotFound);
        _fixture.Journal.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-3/S5")]
    public async Task Delete_SomeoneElsesOrUnknownListing_Is404WithNoStoreCall()
    {
        _fixture.WithTransaction(ManageListingFixture.StoredListing(authorId: _stranger));
        (await Delete().HandleAsync(DeleteCommand(), TestContext.Current.CancellationToken)).Status.ShouldBe(ResultStatus.NotFound);

        _fixture.Listings.Setup(l => l.GetForUpdateAsync(ListingBuilder.ListingId, It.IsAny<CancellationToken>())).ReturnsAsync((Listing?)null);
        (await Delete().HandleAsync(DeleteCommand(), TestContext.Current.CancellationToken)).Status.ShouldBe(ResultStatus.NotFound);
        _fixture.Store.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Delete_BlobFailureAfterTheCommit_StillSucceedsAndIsLoggedByIdAndType()
    {
        var stored = ManageListingFixture.StoredListing(photos: 2);
        var first = stored.Photos[0].Id;
        _fixture.WithTransaction(stored).WithDeletes();
        _fixture.Store.Setup(s => s.DeleteAsync(ListingBuilder.ListingId, first, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new PhotoStoreUnavailableException("blob.core.windows.net secret"));
        var logger = new FakeLogger<DeleteListingHandler>();

        var result = await Delete(logger).HandleAsync(DeleteCommand(), TestContext.Current.CancellationToken);

        result.Status.ShouldBe(ResultStatus.Ok);
        var log = logger.Collector.GetSnapshot().Single(r => r.Id.Id == 8201);
        log.Exception.ShouldBeNull();
        log.Message.ShouldNotContain("blob.core.windows.net");
        logger.Collector.GetSnapshot().ShouldContain(r => r.Id.Id == 8103 && r.Message.Contains("deleted", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Delete_FailedSave_KeepsTheBlobs()
    {
        var stored = ManageListingFixture.StoredListing(photos: 2);
        _fixture.WithTransaction(stored, saveFailure: new TimeoutException("db")).WithDeletes();

        var result = await Delete().HandleAsync(DeleteCommand(), TestContext.Current.CancellationToken);

        result.Status.ShouldBe(ResultStatus.Unavailable);
        _fixture.Journal.Where(entry => entry.StartsWith("delete", StringComparison.Ordinal)).ShouldBeEmpty();
        await Should.ThrowAsync<ArgumentNullException>(() => Delete().HandleAsync(null!, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Delete_ConcurrentChange_Is409()
    {
        _fixture.WithTransaction(ManageListingFixture.StoredListing(), saveFailure: new ListingConcurrencyException()).WithDeletes();

        (await Delete().HandleAsync(DeleteCommand(), TestContext.Current.CancellationToken)).Code.ShouldBe(DomainErrorCodes.ListingModified);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-3/S5")]
    public async Task Delete_RetryAfterALostCommitAnswer_IsSuccessAndTheBlobsAreStillDeleted()
    {
        var first = ManageListingFixture.StoredListing(photos: 2);
        var photoIds = first.Photos.Select(photo => photo.Id).ToList();
        var second = ManageListingFixture.StoredListing(photos: 2);
        second.Delete(ListingBuilder.Now);
        _fixture.WithLostCommitAnswer(first, second).WithDeletes();

        var result = await Delete().HandleAsync(DeleteCommand(), TestContext.Current.CancellationToken);

        result.Status.ShouldBe(ResultStatus.Ok);
        _fixture.Transactions.ShouldBe(2);
        _fixture.Journal.Where(entry => entry.StartsWith("delete", StringComparison.Ordinal)).Count().ShouldBe(photoIds.Count);
        _fixture.Journal.Where(entry => entry.StartsWith("delete", StringComparison.Ordinal)).Distinct().Count().ShouldBe(photoIds.Count);
    }

    [Fact]
    public async Task Delete_RetryFindsSomeoneElsesListing_Is404AndNoBlobIsTouched()
    {
        var first = ManageListingFixture.StoredListing(photos: 1);
        var second = ManageListingFixture.StoredListing(photos: 1, authorId: _stranger);
        second.Delete(ListingBuilder.Now);
        _fixture.WithLostCommitAnswer(first, second).WithDeletes();

        var result = await Delete().HandleAsync(DeleteCommand(), TestContext.Current.CancellationToken);

        result.Status.ShouldBe(ResultStatus.NotFound);
        _fixture.Journal.Where(entry => entry.StartsWith("delete", StringComparison.Ordinal)).ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-3/S2")]
    public async Task Close_RetryAfterALostCommitAnswer_IsIdempotentSuccess()
    {
        var stored = ManageListingFixture.StoredListing();
        _fixture.WithLostCommitAnswer(stored, stored);

        var result = await Close().HandleAsync(CloseCommand(), TestContext.Current.CancellationToken);

        result.Status.ShouldBe(ResultStatus.Ok);
        result.Value.Status.ShouldBe(ListingStatus.Closed);
        _fixture.Journal.Count(entry => entry == "save").ShouldBe(1);
    }

    [Fact]
    public async Task Close_RetryFindsAnotherReason_StaysA409()
    {
        var first = ManageListingFixture.StoredListing();
        var second = Closed();
        _fixture.WithLostCommitAnswer(first, second);

        var result = await Close().HandleAsync(CloseCommand(reason: CloseReason.Other), TestContext.Current.CancellationToken);

        result.Status.ShouldBe(ResultStatus.Conflict);
        result.Code.ShouldBe(DomainErrorCodes.ListingNotActive);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-3/S4")]
    public async Task Reopen_RetryAfterALostCommitAnswer_IsIdempotentSuccess()
    {
        var stored = Closed();
        _fixture.WithLostCommitAnswer(stored, stored);
        QuotaActive(3);

        var result = await Reopen().HandleAsync(ReopenCommand(), TestContext.Current.CancellationToken);

        result.Status.ShouldBe(ResultStatus.Ok);
        result.Value.Status.ShouldBe(ListingStatus.Active);
        _fixture.Journal.Count(entry => entry == "save").ShouldBe(1);
        _fixture.Quota.Verify(q => q.GetAsync(ListingBuilder.AuthorId, It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    // ---- contact ----

    private static ContactRow Row(
        ListingStatus status = ListingStatus.Active,
        bool deleted = false,
        bool showEmail = true,
        string? phone = "+37060000000",
        string? email = "author@example.com",
        Guid? author = null) =>
        new(author ?? ListingBuilder.AuthorId, status, deleted, showEmail, phone, email);

    private async Task<OperationResult<ContactView>> Contact(ContactRow? row, Guid viewer)
    {
        _fixture.Queries.Setup(q => q.GetContactAsync(ListingBuilder.ListingId, It.IsAny<CancellationToken>())).ReturnsAsync(row);
        return await new GetContactHandler(_fixture.Queries.Object).HandleAsync(ListingBuilder.ListingId, viewer, TestContext.Current.CancellationToken);
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-2/S2")]
    [Trait("AC", "FEAT-005/US-2/S3")]
    [InlineData(true, "+37060000000", "author@example.com", "+37060000000")]
    [InlineData(true, null, "author@example.com", null)]
    [InlineData(false, "+37060000000", null, "+37060000000")]
    public async Task Contact_ReturnsOnlyTheValuesOfTheFlagsThatAreSet(bool showEmail, string? phone, string? expectedEmail, string? expectedPhone)
    {
        var result = await Contact(Row(showEmail: showEmail, phone: phone), _stranger);

        result.Status.ShouldBe(ResultStatus.Ok);
        result.Value.Email.ShouldBe(expectedEmail);
        result.Value.Phone.ShouldBe(expectedPhone);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-2/S1")]
    public async Task Contact_NothingShared_IsAnEmptyContact_AndTheEmailIsNeverReturnedWithoutTheFlag()
    {
        var result = await Contact(Row(showEmail: false, phone: null), _stranger);

        result.Value.ShouldBe(new ContactView(null, null));
        (await Contact(Row(showEmail: true, email: null, phone: null), _stranger)).Value.Email.ShouldBeNull();
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-2/S6")]
    [InlineData(ListingStatus.Closed)]
    [InlineData(ListingStatus.Removed)]
    public async Task Contact_NotActive_Is404ForEveryoneButTheAuthor(ListingStatus status)
    {
        (await Contact(Row(status: status), _stranger)).Status.ShouldBe(ResultStatus.NotFound);
        (await Contact(Row(status: status), ListingBuilder.AuthorId)).Status.ShouldBe(ResultStatus.Ok);
    }

    [Fact]
    public async Task Contact_DeletedAndUnknownListing_Are404EvenForTheAuthor()
    {
        (await Contact(Row(deleted: true), ListingBuilder.AuthorId)).Status.ShouldBe(ResultStatus.NotFound);
        (await Contact(null, _stranger)).Status.ShouldBe(ResultStatus.NotFound);
    }

    [Fact]
    public void ContactValues_NeverAppearInToString()
    {
        new ContactView("author@example.com", "+37060000000").ToString().ShouldBe("[redacted]");
        Row().ToString().ShouldBe("[redacted]");
    }
}
