using Main.Application.Abstractions;
using Main.Application.ContactRequests;
using Main.Application.ContactRequests.Create;
using Main.Application.Results;
using Main.Domain.Authors;
using Main.Domain.ContactRequests;
using Main.Domain.Email;
using Main.Domain.Listings;
using Main.UnitTests.TestSupport;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using Moq;

namespace Main.UnitTests.ContactRequests;

/// <summary>Sending a contact request (FEAT-011 T13): the rows written, the order of the checks, every refusal and the limits.</summary>
public sealed class CreateContactRequestHandlerTests : IDisposable
{
    private readonly ContactFixture _fixture = new();
    private readonly FakeLogger<CreateContactRequestHandler> _logger = new();

    public void Dispose() => _fixture.Dispose();

    private CreateContactRequestHandler Handler() => new(
        new CreateContactRequestValidator(Options.Create(_fixture.Options)),
        _fixture.UnitOfWork.Object,
        _fixture.Requests.Object,
        _fixture.Queries.Object,
        _fixture.Authors.Object,
        _fixture.Mails.Object,
        _fixture.Signal.Object,
        _fixture.ExpirySignal.Object,
        _fixture.Ids.Object,
        _fixture.Time,
        Options.Create(_fixture.Options),
        _fixture.Metrics,
        _logger);

    private static CreateContactRequestCommand Command(
        IReadOnlyList<Guid>? attached = null,
        bool consent = true,
        int version = 1,
        Guid? listing = null,
        Guid? user = null) =>
        new(user ?? ContactFixture.Requester, ContactFixture.RequesterEmail, listing ?? ContactFixture.Target, attached ?? [ContactFixture.Own1], consent, version);

    private ContactFixture Ready(int usedToday = 0, DateTimeOffset? oldest = null, params ContactRequest[] pair) =>
        _fixture.WithTransaction().WithHappyReads(usedToday, oldest, pair);

    private async Task<OperationResult<ContactRequestCreated>> RunAsync(CreateContactRequestCommand command) =>
        await Handler().HandleAsync(command, TestContext.Current.CancellationToken);

    // ---- happy path ----

    [Fact]
    [Trait("AC", "FEAT-011/US-1/S1")]
    public async Task Send_HappyPath_WritesTheRequestTheAttachmentsAndOneMailToTheAuthor()
    {
        Ready();

        var result = await RunAsync(Command([ContactFixture.Own1, ContactFixture.Own2]));

        result.Status.ShouldBe(ResultStatus.Created);
        result.Value.ShouldBe(new ContactRequestCreated(ContactFixture.NewRequestId, ContactStatusView.Open, ContactFixture.Now, ContactFixture.Now.AddDays(7)));
        var request = _fixture.Added.ShouldHaveSingleItem();
        request.Id.ShouldBe(ContactFixture.NewRequestId);
        request.Origin.ShouldBe(ContactRequestOrigin.ListingContact);
        request.TargetListingId.ShouldBe(ContactFixture.Target);
        request.AuthorId.ShouldBe(ContactFixture.Author);
        request.RequesterId.ShouldBe(ContactFixture.Requester);
        request.Status.ShouldBe(ContactRequestStatus.Open);
        request.RequesterConsentVersion.ShouldBe((byte)1);
        request.CreatedAt.ShouldBe(ContactFixture.Now);
        request.Attachments.Select(attachment => attachment.ListingId).ShouldBe([ContactFixture.Own1, ContactFixture.Own2]);
        _fixture.Queued.ShouldHaveSingleItem().ShouldBe((EmailKind.ContactRequested, ContactFixture.Author, null, ContactFixture.NewRequestId, ContactFixture.Now));
        _fixture.Commits.ShouldBe(1);
        _fixture.Notifications.ShouldBe(1);
        _fixture.ExpiryNotifications.ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-1/S1")]
    public async Task Send_TheOrderIsLockThenRefreshThenChecksThenCountersThenInsertThenSave()
    {
        Ready();

        await RunAsync(Command());

        _fixture.Journal.ShouldBe(["lock", "upsert", "listing-lock", "listing-lock", "facts", "pair", "usage", "add", "mail:ContactRequested", "save", "commit"]);
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-1/S1")]
    public async Task Send_RefreshesTheRequestersAddressSnapshotFromTheToken()
    {
        Ready();

        await RunAsync(Command());

        _fixture.Authors.Verify(a => a.UpsertAsync(ContactFixture.Requester, ContactFixture.RequesterEmail, ContactFixture.Now, It.IsAny<CancellationToken>()), Times.Once);
    }

    // ---- validation ----

    [Fact]
    [Trait("AC", "FEAT-011/US-1")]
    public async Task Send_WithoutConsent_Is400AndNothingRuns()
    {
        var result = await RunAsync(Command(consent: false));

        result.Status.ShouldBe(ResultStatus.Invalid);
        result.Errors["consent"].ShouldBe([DomainErrorCodesProxy.ConsentRequired]);
        _fixture.UnitOfWork.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-1")]
    public async Task Send_UnknownConsentVersion_Is400()
    {
        var result = await RunAsync(Command(version: 2));

        result.Errors["consentVersion"].ShouldBe(["consentVersion.unknown"]);
        _fixture.UnitOfWork.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-1")]
    public async Task Send_NoAttachment_Is400AttachmentsRequired()
    {
        var result = await RunAsync(Command(attached: []));

        result.Errors["attachments"].ShouldBe(["attachments.required"]);
        _fixture.UnitOfWork.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-1")]
    public async Task Send_FourAttachments_Is400TooMany()
    {
        var result = await RunAsync(Command(attached: [ContactFixture.Own1, ContactFixture.Own2, ContactFixture.Own3, Guid.NewGuid()]));

        result.Errors["attachments"].ShouldBe(["attachments.too-many"]);
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-1")]
    public async Task Send_ADuplicateAttachment_Is400Duplicate()
    {
        var result = await RunAsync(Command(attached: [ContactFixture.Own1, ContactFixture.Own1]));

        result.Errors["attachments"].ShouldBe(["attachments.duplicate"]);
    }

    [Fact]
    public async Task Send_AnEmptyListingIdOrAttachmentId_Is400()
    {
        (await RunAsync(Command(listing: Guid.Empty))).Errors["listingId"].ShouldBe(["listingId.invalid"]);
        (await RunAsync(Command(attached: [Guid.Empty]))).Errors["attachments"].ShouldBe(["attachments.required"]);
    }

    // ---- target and attachments ----

    [Fact]
    [Trait("AC", "FEAT-011/US-1")]
    public async Task Send_ToYourOwnListing_Is409OwnListing()
    {
        Ready();
        _fixture.WithListings(ContactFixture.Facts(ContactFixture.Target, ContactFixture.Requester), ContactFixture.Facts(ContactFixture.Own1, ContactFixture.Requester));

        var result = await RunAsync(Command());

        (result.Status, result.Code).ShouldBe((ResultStatus.Conflict, "own-listing"));
        _fixture.Added.ShouldBeEmpty();
        _fixture.Commits.ShouldBe(0);
    }

    [Theory]
    [InlineData(ListingStatus.Closed, false, false)]
    [InlineData(ListingStatus.Removed, false, false)]
    [InlineData(ListingStatus.Active, true, false)]
    [InlineData(ListingStatus.Active, false, true)]
    [Trait("AC", "FEAT-011/US-1")]
    public async Task Send_ToAListingThatIsNotActiveDeletedOrWhoseAuthorIsErased_Is409NotContactable(ListingStatus status, bool deleted, bool erased)
    {
        Ready();
        _fixture.WithListings(ContactFixture.Facts(ContactFixture.Target, ContactFixture.Author, status, deleted, erased), ContactFixture.Facts(ContactFixture.Own1, ContactFixture.Requester));

        var result = await RunAsync(Command());

        (result.Status, result.Code).ShouldBe((ResultStatus.Conflict, "listing-not-contactable"));
        _fixture.Added.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-1")]
    public async Task Send_ToAnUnknownListing_IsTheSame409()
    {
        Ready();
        _fixture.WithListings(ContactFixture.Facts(ContactFixture.Own1, ContactFixture.Requester));

        var result = await RunAsync(Command());

        (result.Status, result.Code).ShouldBe((ResultStatus.Conflict, "listing-not-contactable"));
    }

    [Theory]
    [InlineData("foreign")]
    [InlineData("closed")]
    [InlineData("deleted")]
    [InlineData("removed")]
    [InlineData("unknown")]
    [Trait("AC", "FEAT-011/US-1")]
    public async Task Send_AnAttachmentThatIsNotYoursNotActiveDeletedOrUnknown_IsOneAndTheSameCode(string problem)
    {
        Ready();
        var attached = problem switch
        {
            "foreign" => ContactFixture.Facts(ContactFixture.Own1, ContactFixture.Stranger),
            "closed" => ContactFixture.Facts(ContactFixture.Own1, ContactFixture.Requester, ListingStatus.Closed),
            "deleted" => ContactFixture.Facts(ContactFixture.Own1, ContactFixture.Requester, deleted: true),
            "removed" => ContactFixture.Facts(ContactFixture.Own1, ContactFixture.Requester, ListingStatus.Removed),
            _ => null,
        };
        _fixture.WithListings(attached is null
            ? [ContactFixture.Facts(ContactFixture.Target, ContactFixture.Author)]
            : [ContactFixture.Facts(ContactFixture.Target, ContactFixture.Author), attached]);

        var result = await RunAsync(Command());

        (result.Status, result.Code).ShouldBe((ResultStatus.Conflict, "attachment-not-eligible"));
        _fixture.Added.ShouldBeEmpty();
    }

    // ---- repeat rules ----

    [Fact]
    [Trait("AC", "FEAT-011/BR-3")]
    public async Task Send_WhileARequestIsOpen_Is409ContactRequestOpen()
    {
        Ready(pair: ContactFixture.PairRequest(TimeSpan.FromDays(1)));

        var result = await RunAsync(Command());

        (result.Status, result.Code).ShouldBe((ResultStatus.Conflict, "contact-request-open"));
        _fixture.Added.ShouldBeEmpty();
        _fixture.Queued.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-011/BR-3")]
    public async Task Send_AfterTheOpenRequestExpired_ItIsStoredAsExpiredWithOneMail_AndNoNewRequestIsAllowedDuringTheCooldown()
    {
        // Expired 2 hours ago: stored as Expired now (committed with its mail), and the 24 h cool-down from its expiry still applies.
        var overdue = ContactFixture.PairRequest(TimeSpan.FromDays(7) + TimeSpan.FromHours(2));
        Ready(pair: overdue);

        var result = await RunAsync(Command());

        (result.Status, result.Code).ShouldBe((ResultStatus.Conflict, "contact-cooldown"));
        result.AvailableAgainAt.ShouldBe(overdue.ExpiresAt.AddHours(24));
        overdue.Status.ShouldBe(ContactRequestStatus.Expired);
        _fixture.Queued.ShouldHaveSingleItem().ShouldBe((EmailKind.ContactNotAccepted, ContactFixture.Requester, null, overdue.Id, ContactFixture.Now));
        _fixture.Commits.ShouldBe(1);
        _fixture.Journal.ShouldBe(["lock", "upsert", "listing-lock", "listing-lock", "facts", "pair", "mail:ContactNotAccepted", "save", "commit"]);
        _fixture.Added.ShouldBeEmpty();
        _fixture.Notifications.ShouldBe(1);
        _fixture.ExpiryNotifications.ShouldBe(0);
    }

    [Fact]
    [Trait("AC", "FEAT-011/BR-3")]
    public async Task Send_ALongOverdueRequest_IsExpiredFirst_ThenTheNewRequestIsInserted()
    {
        var overdue = ContactFixture.PairRequest(TimeSpan.FromDays(10));
        Ready(pair: overdue);

        var result = await RunAsync(Command());

        result.Status.ShouldBe(ResultStatus.Created);
        overdue.Status.ShouldBe(ContactRequestStatus.Expired);
        _fixture.Journal.ShouldBe(["lock", "upsert", "listing-lock", "listing-lock", "facts", "pair", "mail:ContactNotAccepted", "save", "usage", "add", "mail:ContactRequested", "save", "commit"]);
        _fixture.Queued.Select(mail => mail.Kind).ShouldBe([EmailKind.ContactNotAccepted, EmailKind.ContactRequested]);
    }

    [Theory]
    [InlineData(23, false)]
    [InlineData(25, true)]
    [Trait("AC", "FEAT-011/US-1")]
    public async Task Send_AfterADeclinedRequest_IsRefusedAt23HoursAndAllowedAt25(int hoursSinceDecline, bool allowed)
    {
        Ready(pair: ContactFixture.PairRequest(TimeSpan.FromHours(hoursSinceDecline + 2), (request, created) => request.Decline(ContactFixture.Now.AddHours(-hoursSinceDecline))));

        var result = await RunAsync(Command());

        (result.Status == ResultStatus.Created).ShouldBe(allowed);
        if (!allowed)
        {
            (result.Status, result.Code).ShouldBe((ResultStatus.Conflict, "contact-cooldown"));
            result.AvailableAgainAt.ShouldBe(ContactFixture.Now.AddHours(1));
        }
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-1")]
    public async Task Send_RightAfterAWithdrawal_StartsTheSameCooldown()
    {
        Ready(pair: ContactFixture.PairRequest(TimeSpan.FromHours(3), (request, _) => request.Withdraw(ContactFixture.Now.AddHours(-1))));

        var result = await RunAsync(Command());

        (result.Status, result.Code).ShouldBe((ResultStatus.Conflict, "contact-cooldown"));
        result.AvailableAgainAt.ShouldBe(ContactFixture.Now.AddHours(23));
    }

    [Fact]
    [Trait("AC", "FEAT-011/BR-3")]
    public async Task Send_AfterAnAcceptedRequest_Is409AlreadyShared()
    {
        Ready(pair: ContactFixture.PairRequest(TimeSpan.FromDays(30), (request, created) => request.Accept(created.AddHours(1))));

        var result = await RunAsync(Command());

        (result.Status, result.Code).ShouldBe((ResultStatus.Conflict, "contact-already-shared"));
    }

    // ---- daily limit ----

    [Fact]
    [Trait("AC", "FEAT-011/BR-2")]
    public async Task Send_TheTenthRequestOfTheDay_IsAllowed()
    {
        Ready(usedToday: 9, oldest: ContactFixture.Now.AddHours(-5));

        (await RunAsync(Command())).Status.ShouldBe(ResultStatus.Created);
    }

    [Fact]
    [Trait("AC", "FEAT-011/BR-2")]
    public async Task Send_TheEleventhRequest_Is429WithTheTimeTheOldestFreesASlot()
    {
        Ready(usedToday: 10, oldest: ContactFixture.Now.AddHours(-5));

        var result = await RunAsync(Command());

        (result.Status, result.Code).ShouldBe((ResultStatus.TooManyRequests, "contact-daily-limit"));
        result.RetryAfter.ShouldBe(TimeSpan.FromHours(19));
        result.AvailableAgainAt.ShouldBe(ContactFixture.Now.AddHours(19));
        _fixture.Added.ShouldBeEmpty();
        _fixture.Notifications.ShouldBe(0);
    }

    [Fact]
    [Trait("AC", "FEAT-011/BR-2")]
    public async Task Send_TheUsageIsCountedOverTheRollingDay_WhateverBecameOfTheRequests()
    {
        Ready();

        await RunAsync(Command());

        _fixture.Queries.Verify(q => q.GetUsageAsync(ContactFixture.Requester, ContactFixture.Now.AddHours(-24), It.IsAny<CancellationToken>()), Times.Once);
    }

    // ---- account, lock, database ----

    [Fact]
    [Trait("AC", "FEAT-011/US-4")]
    public async Task Send_WithATokenOfAnErasedAccount_Is401AccountDeleted_AndNothingIsWritten()
    {
        Ready();
        _fixture.UpsertFailure = new AccountErasedException();

        var result = await RunAsync(Command());

        (result.Status, result.Code).ShouldBe((ResultStatus.Unauthorized, "account-deleted"));
        _fixture.Added.ShouldBeEmpty();
        _fixture.Journal.ShouldNotContain("save");
        _fixture.Notifications.ShouldBe(0);
    }

    [Fact]
    [Trait("AC", "FEAT-011/BR-2")]
    public async Task Send_WhenTheLockIsNotGranted_Is409TryAgain_AndNothingElseRuns()
    {
        Ready();
        _fixture.LockGranted = false;

        var result = await RunAsync(Command());

        (result.Status, result.Code).ShouldBe((ResultStatus.Conflict, "try-again"));
        _fixture.Journal.ShouldBe(["lock", "rollback"]);
    }

    [Fact]
    [Trait("AC", "FEAT-011/BR-3")]
    public async Task Send_WhenTheUniqueIndexRefusesTheRow_Is409ContactRequestOpen()
    {
        Ready();
        _fixture.SaveFailure = new UniqueConstraintViolationException();

        var result = await RunAsync(Command());

        (result.Status, result.Code).ShouldBe((ResultStatus.Conflict, "contact-request-open"));
        _fixture.Notifications.ShouldBe(0);
    }

    [Fact]
    public async Task Send_WhenARowVersionClashes_AsksToTryAgain()
    {
        Ready();
        _fixture.SaveFailure = new ListingConcurrencyException();

        var result = await RunAsync(Command());

        (result.Status, result.Code).ShouldBe((ResultStatus.Conflict, "try-again"));
    }

    [Fact]
    public async Task Send_WhenTheDatabaseFails_Is503_AndTheLogHasNoAddress()
    {
        Ready();
        _fixture.SaveFailure = new InvalidOperationException("server my-secret-server.database.windows.net refused " + ContactFixture.RequesterEmail);

        var result = await RunAsync(Command());

        (result.Status, result.Code).ShouldBe((ResultStatus.Unavailable, "database-unavailable"));
        var log = string.Join('\n', _logger.Collector.GetSnapshot().Select(record => record.Message));
        log.ShouldNotContain("@");
        log.ShouldNotContain("my-secret-server");
        _fixture.Notifications.ShouldBe(0);
    }

    [Fact]
    [Trait("AC", "FEAT-011/NFR-privacy")]
    public async Task Send_LogsIdsAndCodesOnly()
    {
        Ready();

        await RunAsync(Command());

        var records = _logger.Collector.GetSnapshot();
        records.Select(record => record.Id.Id).ShouldBe([8811]);
        var text = string.Join('\n', records.Select(record => record.Message));
        text.ShouldContain(ContactFixture.NewRequestId.ToString());
        text.ShouldNotContain("@");
    }

    [Fact]
    public async Task Send_ARefusal_IsLoggedWithItsCode_AndCountedInTheMetric()
    {
        Ready(pair: ContactFixture.PairRequest(TimeSpan.FromDays(1)));
        using var refused = new Microsoft.Extensions.Diagnostics.Metrics.Testing.MetricCollector<long>(_fixture.Meters, "AIAnimalFind.Main", "main.contact_requests.refused");

        await RunAsync(Command());

        _logger.Collector.GetSnapshot().Single().Message.ShouldContain("contact-request-open");
        refused.GetMeasurementSnapshot().Single().Tags["code"].ShouldBe("contact-request-open");
    }

    [Fact]
    public async Task Send_CancellationPropagates()
    {
        Ready();
        _fixture.UnitOfWork.Setup(u => u.RunAsync(It.IsAny<Func<CancellationToken, Task<bool>>>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new OperationCanceledException());

        await Should.ThrowAsync<OperationCanceledException>(() => RunAsync(Command()));
    }

    [Fact]
    public async Task Command_ToString_HidesTheAddress()
    {
        Command().ToString().ShouldNotContain("@");
        await Task.CompletedTask;
    }

    [Fact]
    [Trait("AC", "FEAT-011/BR-6")]
    public async Task Send_TakesTheListingLocksAfterTheUserLock_InAscendingIdOrder()
    {
        Ready();

        await RunAsync(Command([ContactFixture.Own2, ContactFixture.Own1]));

        _fixture.Journal.Take(5).ShouldBe(["lock", "upsert", "listing-lock", "listing-lock", "listing-lock"]);
        _fixture.ListingLocks.ShouldBe([.. new[] { ContactFixture.Target, ContactFixture.Own1, ContactFixture.Own2 }.Order()]);
    }

    [Fact]
    [Trait("AC", "FEAT-011/BR-6")]
    public async Task Send_WhenAListingLockIsNotGranted_Is409TryAgain_AndNothingIsRead()
    {
        Ready();
        _fixture.ListingLockGranted = false;

        var result = await RunAsync(Command());

        (result.Status, result.Code).ShouldBe((ResultStatus.Conflict, "try-again"));
        _fixture.Journal.ShouldNotContain("facts");
        _fixture.Added.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-011/BR-6")]
    public async Task Send_WhenTheTargetLeftActiveBeforeTheLockWasGranted_IsRefusedFromTheStateReadAfterTheLock()
    {
        Ready();
        // The close committed while the sender waited for the lock: the facts read after it show the listing as closed.
        _fixture.UnitOfWork.Setup(u => u.AcquireListingContactLockAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                _fixture.WithListings(ContactFixture.Facts(ContactFixture.Target, ContactFixture.Author, ListingStatus.Closed), ContactFixture.Facts(ContactFixture.Own1, ContactFixture.Requester));
                return Task.FromResult(true);
            });

        var result = await RunAsync(Command());

        (result.Status, result.Code).ShouldBe((ResultStatus.Conflict, "listing-not-contactable"));
        _fixture.Added.ShouldBeEmpty();
    }

    private static class DomainErrorCodesProxy
    {
        public const string ConsentRequired = Main.Domain.DomainErrorCodes.ConsentRequired;
    }
}
