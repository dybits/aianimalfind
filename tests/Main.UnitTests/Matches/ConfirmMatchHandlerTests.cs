using Main.Application.Abstractions;
using Main.Application.ContactRequests;
using Main.Application.Listings.ChipMatching;
using Main.Application.Listings.Matches;
using Main.Application.Observability;
using Main.Application.Results;
using Main.Domain;
using Main.Domain.Authors;
using Main.Domain.ContactRequests;
using Main.Domain.Email;
using Main.Domain.Listings;
using Main.Domain.Matching;
using Main.UnitTests.TestSupport;
using Microsoft.Extensions.Diagnostics.Metrics.Testing;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using Moq;

namespace Main.UnitTests.Matches;

/// <summary>Confirming a match (FEAT-029 T4): the pinned order of the checks, every refusal, the repeat, the rows written and the signals.</summary>
public sealed class ConfirmMatchHandlerTests : IDisposable
{
    private static readonly Guid _me = ContactFixture.Requester;
    private static readonly Guid _theirListing = ContactFixture.Target;
    private static readonly Guid _theirAuthor = ContactFixture.Author;
    private static readonly DateTimeOffset _now = ContactFixture.Now;
    private static readonly Guid _reverseRequest = Guid.Parse("cccccccc-0000-0000-0000-0000000000bb");

    private readonly ContactFixture _fixture = new();
    private readonly Mock<IListingQueries> _listings = new(MockBehavior.Strict);
    private readonly Mock<IChipMatchQueries> _chip = new(MockBehavior.Strict);
    private readonly Mock<IAiResultsReader> _results = new(MockBehavior.Strict);
    private readonly Mock<IMatchDismissals> _dismissals = new(MockBehavior.Strict);
    private readonly Mock<IMatchConfirmations> _confirmations = new(MockBehavior.Strict);
    private readonly FakeLogger<ConfirmMatchHandler> _logger = new();
    private readonly Listing _own = ManageListingFixture.StoredListing(ListingType.Lost, photos: 1, authorId: _me);
    private List<ContactRequest> _pair = [];
    private IReadOnlyList<ReverseRequestFact> _reverse = [];
    private MatchConfirmation? _existing;
    private bool _dismissedAfterLock;
    private bool _dismissedBeforeLock;
    private bool _afterLock;

    public ConfirmMatchHandlerTests() => Wire();

    public void Dispose() => _fixture.Dispose();

    private MatchConfirmation? Stored { get; set; }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static ConfirmMatchCommand Command(Guid? user = null, bool consent = true, int version = 1, Guid? listing = null, Guid? counterpart = null) =>
        new(user ?? _me, ContactFixture.RequesterEmail, listing ?? Guid.Empty, counterpart ?? _theirListing, consent, version);

    private static MetricCollector<long> Collect(TestMeterFactory meters, string name) => new(meters, MainMetrics.MeterName, name);

    private static ContactRequest Ended(ContactRequestStatus status, TimeSpan? closedAgo = null)
    {
        var request = ContactFixture.PairRequest(TimeSpan.FromDays(3));
        var closedAt = _now - (closedAgo ?? TimeSpan.FromDays(1));
        switch (status)
        {
            case ContactRequestStatus.Accepted:
                request.Accept(request.CreatedAt.AddHours(1));
                break;
            case ContactRequestStatus.Declined:
                request.Decline(closedAt);
                break;
        }

        return request;
    }

    private ConfirmMatchHandler Handler() => new(
        new ConfirmMatchValidator(Options.Create(_fixture.Options)),
        _listings.Object,
        _chip.Object,
        _results.Object,
        _dismissals.Object,
        _confirmations.Object,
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

    private async Task<OperationResult<MatchConfirmationResult>> RunAsync(ConfirmMatchCommand? command = null) =>
        await Handler().HandleAsync(command ?? Command(listing: _own.Id), Ct);

    private void Wire()
    {
        _fixture.WithTransaction();
        _fixture.WithListings(ContactFixture.Facts(_theirListing, _theirAuthor), ContactFixture.Facts(_own.Id, _me));
        _fixture.Queries.Setup(q => q.GetUsageAsync(_me, It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                _fixture.Journal.Add("usage");
                return Task.FromResult(new RequestUsage(0, null));
            });
        _fixture.Requests.Setup(r => r.GetPairForUpdateAsync(_me, _theirListing, It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                _fixture.Journal.Add("pair");
                return Task.FromResult<IReadOnlyList<ContactRequest>>(_pair);
            });
        _fixture.Queries.Setup(q => q.GetMatchContactFactsAsync(_me, _own.Id, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<DateTimeOffset>(), It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                _fixture.Journal.Add("reverse");
                return Task.FromResult<IReadOnlyDictionary<Guid, MatchContactFacts>>(new Dictionary<Guid, MatchContactFacts> { [_theirListing] = new([], _reverse) });
            });
        _fixture.UnitOfWork.Setup(u => u.AcquireUserQuotaLockAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                _afterLock = true;
                _fixture.Journal.Add("lock");
                return Task.FromResult(_fixture.LockGranted);
            });

        _listings.Setup(q => q.GetPublicAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid id, CancellationToken _) => id == _own.Id ? ManageListingFixture.RowOf(_own) : null);
        _dismissals.Setup(d => d.GetDismissedAsync(_own.Id, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                _fixture.Journal.Add(_afterLock ? "dismissed-again" : "dismissed");
                var dismissed = _afterLock ? _dismissedAfterLock : _dismissedBeforeLock;
                return Task.FromResult<IReadOnlySet<Guid>>(dismissed ? new HashSet<Guid> { _theirListing } : new HashSet<Guid>());
            });
        _chip.Setup(c => c.IsLiveChipMatchAsync(_own.Id, _theirListing, It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                _fixture.Journal.Add("chip-test");
                return Task.FromResult(true);
            });
        _confirmations.Setup(c => c.GetAsync(_own.Id, _theirListing, It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                _fixture.Journal.Add("confirmation");
                return Task.FromResult(_existing);
            });
        _confirmations.Setup(c => c.Add(It.IsAny<MatchConfirmation>())).Callback<MatchConfirmation>(row =>
        {
            _fixture.Journal.Add("confirmation-add");
            Stored = row;
        });
    }

    private void AiMatch(bool inDocument = true, AiResultsStatus status = AiResultsStatus.Read)
    {
        _chip.Setup(c => c.IsLiveChipMatchAsync(_own.Id, _theirListing, It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                _fixture.Journal.Add("chip-test");
                return Task.FromResult(false);
            });
        var items = inDocument ? new[] { new AiMatchItem(_theirListing, 0.9, "Under1Km", 2, ["SimilarAppearance"]) } : [];
        _results.Setup(r => r.ReadMatchesAsync(_own.Id, It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                _fixture.Journal.Add(_afterLock ? "blob-after-lock" : "blob");
                return Task.FromResult(status == AiResultsStatus.Read ? new AiResultsRead(status, new AiMatchesDocument("Analysed", null, items)) : status == AiResultsStatus.NotFound ? AiResultsRead.NotFound : AiResultsRead.Unreadable);
            });
    }

    // ---- happy path ----

    [Fact]
    [Trait("AC", "FEAT-029/US-1/S3")]
    public async Task Confirm_ChipMatch_StoresTheMatchRequest_TheFeedbackRowAndOneMail_WithoutReadingTheBlob()
    {
        var result = await RunAsync();

        result.Status.ShouldBe(ResultStatus.Created);
        result.Value.ShouldBe(new MatchConfirmationResult(MatchConfirmationStatus.Sent, ContactFixture.NewRequestId, _now, _now.AddDays(7)));
        var request = _fixture.Added.ShouldHaveSingleItem();
        request.Origin.ShouldBe(ContactRequestOrigin.MatchConfirmation);
        request.TargetListingId.ShouldBe(_theirListing);
        request.AuthorId.ShouldBe(_theirAuthor);
        request.RequesterId.ShouldBe(_me);
        request.RequesterConsentVersion.ShouldBe((byte)_fixture.Options.MatchConsentVersion);
        request.Attachments.Select(a => a.ListingId).ShouldBe([_own.Id]);
        _fixture.Queued.ShouldHaveSingleItem().ShouldBe((EmailKind.ContactRequested, _theirAuthor, null, ContactFixture.NewRequestId, _now));
        Stored.ShouldNotBeNull().Kind.ShouldBe(MatchConfirmationKind.Chip);
        Stored.ListingId.ShouldBe(_own.Id);
        Stored.CounterpartListingId.ShouldBe(_theirListing);
        Stored.ConfirmedAt.ShouldBe(_now);
        _fixture.Commits.ShouldBe(1);
        _fixture.Notifications.ShouldBe(1);
        _fixture.ExpiryNotifications.ShouldBe(1);
        _results.Verify(r => r.ReadMatchesAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-029/US-1/S1")]
    public async Task Confirm_AiMatch_ReadsTheBlobOutsideTheTransaction_AndStoresKindAi()
    {
        AiMatch();

        var result = await RunAsync();

        result.Status.ShouldBe(ResultStatus.Created);
        Stored.ShouldNotBeNull().Kind.ShouldBe(MatchConfirmationKind.Ai);
        _fixture.Journal.ShouldContain("blob");
        _fixture.Journal.ShouldNotContain("blob-after-lock");
        _fixture.Journal.IndexOf("blob").ShouldBeLessThan(_fixture.Journal.IndexOf("lock"));
        _results.Verify(r => r.ReadMatchesAsync(_own.Id, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-029/US-1/S1")]
    public async Task Confirm_TheOrderIsDismissedMatchTestLockUpsertListingLocksFactsDismissedAgainConfirmationPairReverseUsageAddMailConfirmationSave()
    {
        await RunAsync();

        _fixture.Journal.ShouldBe(
        [
            "dismissed", "chip-test", "lock", "upsert", "listing-lock", "listing-lock", "facts", "dismissed-again", "confirmation", "pair", "reverse", "usage", "add", "mail:ContactRequested", "confirmation-add", "save", "commit",
        ]);
    }

    [Fact]
    [Trait("AC", "FEAT-029/US-1/S1")]
    public async Task Confirm_LocksBothListingsInAscendingIdOrder()
    {
        await RunAsync();

        _fixture.ListingLocks.ShouldBe([_own.Id, _theirListing], ignoreOrder: true);
        _fixture.ListingLocks.ShouldBe([.. _fixture.ListingLocks.Order()]);
    }

    [Fact]
    [Trait("AC", "FEAT-029/US-1/S1")]
    public async Task Confirm_RefreshesTheCallersAddressSnapshotFromTheToken()
    {
        await RunAsync();

        _fixture.Authors.Verify(a => a.UpsertAsync(_me, ContactFixture.RequesterEmail, _now, It.IsAny<CancellationToken>()), Times.Once);
    }

    // ---- validation ----

    [Fact]
    [Trait("AC", "FEAT-029/US-1/S4")]
    public async Task Confirm_WithoutConsent_Is400AndNothingRuns()
    {
        var result = await RunAsync(Command(consent: false, listing: _own.Id));

        result.Status.ShouldBe(ResultStatus.Invalid);
        result.Errors["consent"].ShouldBe(["consent.required"]);
        _listings.VerifyNoOtherCalls();
        _fixture.UnitOfWork.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    [Trait("AC", "FEAT-029/US-1/S4")]
    public async Task Confirm_UnknownConsentVersion_Is400(int version)
    {
        var result = await RunAsync(Command(version: version, listing: _own.Id));

        result.Errors["consentVersion"].ShouldBe(["consentVersion.unknown"]);
        _fixture.UnitOfWork.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Confirm_TheVersionIsTheMatchVersionNotTheListingContactVersion()
    {
        _fixture.Options.MatchConsentVersion = 3;

        (await RunAsync(Command(version: 1, listing: _own.Id))).Status.ShouldBe(ResultStatus.Invalid);
        (await RunAsync(Command(version: 3, listing: _own.Id))).Status.ShouldBe(ResultStatus.Created);
    }

    [Fact]
    public async Task Confirm_SameOrEmptyIds_Is400()
    {
        (await RunAsync(Command(listing: _own.Id, counterpart: _own.Id))).Errors.ShouldContainKey("counterpartId");
        (await RunAsync(Command(listing: _own.Id, counterpart: Guid.Empty))).Errors.ShouldContainKey("counterpartId");
        (await RunAsync(Command(listing: Guid.Empty))).Errors.ShouldContainKey("listingId");
    }

    // ---- before the transaction ----

    [Fact]
    [Trait("AC", "FEAT-029/US-1/S15")]
    public async Task Confirm_ForeignListing_Is404ListingNotFound_AndNothingElseRuns()
    {
        var result = await RunAsync(Command(user: Guid.NewGuid(), listing: _own.Id));

        result.Status.ShouldBe(ResultStatus.NotFound);
        result.Code.ShouldBe(ResultCodes.ListingNotFound);
        _dismissals.VerifyNoOtherCalls();
        _chip.VerifyNoOtherCalls();
        _fixture.UnitOfWork.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-029/US-1/S15")]
    public async Task Confirm_UnknownListingId_Is404()
    {
        var result = await RunAsync(Command(listing: Guid.NewGuid()));

        result.Code.ShouldBe(ResultCodes.ListingNotFound);
    }

    [Fact]
    [Trait("AC", "FEAT-029/US-1/S11")]
    public async Task Confirm_OwnListingDeleted_Is404()
    {
        _own.Delete(_now);
        _listings.Setup(q => q.GetPublicAsync(_own.Id, It.IsAny<CancellationToken>())).ReturnsAsync(ManageListingFixture.RowOf(_own));

        var result = await RunAsync();

        result.Code.ShouldBe(ResultCodes.ListingNotFound);
        _fixture.UnitOfWork.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-029/US-1/S11")]
    public async Task Confirm_OwnListingClosed_Is409ListingNotActive()
    {
        _own.Close(CloseReason.Reunited, _now);
        _listings.Setup(q => q.GetPublicAsync(_own.Id, It.IsAny<CancellationToken>())).ReturnsAsync(ManageListingFixture.RowOf(_own));

        var result = await RunAsync();

        result.Status.ShouldBe(ResultStatus.Conflict);
        result.Code.ShouldBe(DomainErrorCodes.ListingNotActive);
        _dismissals.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-029/US-1/S14")]
    public async Task Confirm_DismissedByMe_Is409MatchDismissed_BeforeTheMatchTest()
    {
        _dismissedBeforeLock = true;

        var result = await RunAsync();

        result.Status.ShouldBe(ResultStatus.Conflict);
        result.Code.ShouldBe(ResultCodes.MatchDismissed);
        _chip.VerifyNoOtherCalls();
        _results.VerifyNoOtherCalls();
        _fixture.UnitOfWork.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-029/US-1/S10")]
    public async Task Confirm_NotAMatch_Is404MatchNotFound_AndNoFactOfTheCounterpartIsRead()
    {
        AiMatch(inDocument: false);

        var result = await RunAsync();

        result.Status.ShouldBe(ResultStatus.NotFound);
        result.Code.ShouldBe(ResultCodes.MatchNotFound);
        _fixture.Queries.Verify(q => q.GetListingFactsAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()), Times.Never);
        _fixture.UnitOfWork.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData(AiResultsStatus.NotFound)]
    [InlineData(AiResultsStatus.Unreadable)]
    [Trait("AC", "FEAT-029/US-1/S10")]
    public async Task Confirm_MissingOrUnreadableDocument_Is404MatchNotFound(AiResultsStatus status)
    {
        AiMatch(status: status);

        var result = await RunAsync();

        result.Code.ShouldBe(ResultCodes.MatchNotFound);
    }

    [Fact]
    [Trait("AC", "FEAT-029/NFR-Availability")]
    public async Task Confirm_MatchTestFailsOnTheDatabase_Is503()
    {
        _chip.Setup(c => c.IsLiveChipMatchAsync(_own.Id, _theirListing, It.IsAny<CancellationToken>())).ThrowsAsync(new InvalidOperationException("db"));

        var result = await RunAsync();

        result.Status.ShouldBe(ResultStatus.Unavailable);
        result.Code.ShouldBe(ResultCodes.DatabaseUnavailable);
    }

    // ---- inside the transaction ----

    [Fact]
    [Trait("AC", "FEAT-029/NFR-Concurrency")]
    public async Task Confirm_UserLockNotGranted_Is409TryAgain_AndNothingElseRunsInside()
    {
        _fixture.LockGranted = false;

        var result = await RunAsync();

        result.Code.ShouldBe(ResultCodes.TryAgain);
        _fixture.Journal.ShouldBe(["dismissed", "chip-test", "lock", "rollback"]);
    }

    [Fact]
    [Trait("AC", "FEAT-029/NFR-Concurrency")]
    public async Task Confirm_ListingLockNotGranted_Is409TryAgain()
    {
        _fixture.ListingLockGranted = false;

        var result = await RunAsync();

        result.Code.ShouldBe(ResultCodes.TryAgain);
        _fixture.Added.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-029/US-1/S17")]
    public async Task Confirm_ErasedAccount_Is401AccountDeleted_AndLogsTheRefusal()
    {
        _fixture.UpsertFailure = new AccountErasedException();

        var result = await RunAsync();

        result.Status.ShouldBe(ResultStatus.Unauthorized);
        result.Code.ShouldBe(ResultCodes.AccountDeleted);
        _logger.Collector.GetSnapshot().ShouldContain(record => record.Id.Id == 8704);
        _fixture.Added.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("unavailable")]
    [InlineData("deleted")]
    [InlineData("erased")]
    [InlineData("missing")]
    [InlineData("own-author")]
    [Trait("AC", "FEAT-029/US-1/S11")]
    public async Task Confirm_CounterpartNoLongerContactable_Is409ListingNotContactable(string why)
    {
        var counterpart = why switch
        {
            "unavailable" => ContactFixture.Facts(_theirListing, _theirAuthor, ListingStatus.Closed),
            "deleted" => ContactFixture.Facts(_theirListing, _theirAuthor, deleted: true),
            "erased" => ContactFixture.Facts(_theirListing, _theirAuthor, erased: true),
            "own-author" => ContactFixture.Facts(_theirListing, _me),
            _ => null,
        };
        _fixture.WithListings([.. new[] { counterpart, ContactFixture.Facts(_own.Id, _me) }.OfType<ContactListingFacts>()]);

        var result = await RunAsync();

        result.Status.ShouldBe(ResultStatus.Conflict);
        result.Code.ShouldBe(ResultCodes.ListingNotContactable);
        _fixture.Added.ShouldBeEmpty();
        Stored.ShouldBeNull();
        _fixture.Notifications.ShouldBe(0);
    }

    [Fact]
    [Trait("AC", "FEAT-029/US-1/S11")]
    public async Task Confirm_OwnListingLeftActiveInTheMeantime_Is409ListingNotActive()
    {
        _fixture.WithListings(ContactFixture.Facts(_theirListing, _theirAuthor), ContactFixture.Facts(_own.Id, _me, ListingStatus.Closed));

        var result = await RunAsync();

        result.Code.ShouldBe(DomainErrorCodes.ListingNotActive);
    }

    [Fact]
    [Trait("AC", "FEAT-029/US-1/S14")]
    public async Task Confirm_DismissalCommittedBeforeTheLock_WinsTheRace()
    {
        _dismissedAfterLock = true;

        var result = await RunAsync();

        result.Code.ShouldBe(ResultCodes.MatchDismissed);
        _fixture.Added.ShouldBeEmpty();
    }

    // ---- the pair rules ----

    [Fact]
    [Trait("AC", "FEAT-029/US-1/S8")]
    public async Task Confirm_AddressesAlreadyExchangedWithoutAConfirmation_Is409ContactAlreadyShared()
    {
        _pair = [Ended(ContactRequestStatus.Accepted)];

        var result = await RunAsync();

        result.Code.ShouldBe(ResultCodes.ContactAlreadyShared);
        _fixture.Added.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-029/US-1/S8")]
    public async Task Confirm_TheOtherPersonAcceptedMyListingRequest_AndNoConfirmation_Is409ContactAlreadyShared()
    {
        _reverse = [new ReverseRequestFact(_reverseRequest, ContactRequestStatus.Accepted, _now.AddDays(3))];

        var result = await RunAsync();

        result.Code.ShouldBe(ResultCodes.ContactAlreadyShared);
    }

    [Fact]
    [Trait("AC", "FEAT-029/US-1/S7")]
    public async Task Confirm_TheOtherPersonAlreadyMarkedTheMatch_Is409MatchRequestReceived_WithTheirRequestId_AndStoresNothing()
    {
        _reverse = [new ReverseRequestFact(_reverseRequest, ContactRequestStatus.Open, _now.AddDays(3))];

        var result = await RunAsync();

        result.Status.ShouldBe(ResultStatus.Conflict);
        result.Code.ShouldBe(ResultCodes.MatchRequestReceived);
        result.RelatedId.ShouldBe(_reverseRequest);
        _fixture.Added.ShouldBeEmpty();
        Stored.ShouldBeNull();
        _fixture.Queued.ShouldBeEmpty();
        _fixture.Notifications.ShouldBe(0);
    }

    [Fact]
    [Trait("AC", "FEAT-029/US-1/S7")]
    public async Task Confirm_TheOtherRequestOverdue_IsEnded_AndTheConfirmationGoesThrough()
    {
        _reverse = [new ReverseRequestFact(_reverseRequest, ContactRequestStatus.Open, _now.AddMinutes(-1))];

        var result = await RunAsync();

        result.Status.ShouldBe(ResultStatus.Created);
    }

    [Theory]
    [Trait("AC", "FEAT-029/US-3/S2")]
    [InlineData(ContactRequestStatus.Declined)]
    [InlineData(ContactRequestStatus.Cancelled)]
    [InlineData(ContactRequestStatus.Expired)]
    public async Task Confirm_TheOtherSideConfirmedEarlierAndItEnded_StoresMyOwnRowForMyDirection_NotMerged(ContactRequestStatus theirs)
    {
        _reverse = [new ReverseRequestFact(_reverseRequest, theirs, _now.AddDays(-1))];

        var result = await RunAsync();

        result.Status.ShouldBe(ResultStatus.Created);
        var row = Stored.ShouldNotBeNull();
        row.ListingId.ShouldBe(_own.Id);
        row.CounterpartListingId.ShouldBe(_theirListing);
        _confirmations.Verify(c => c.Add(It.IsAny<MatchConfirmation>()), Times.Once);
        _confirmations.Verify(c => c.GetAsync(_theirListing, It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-029/US-1/S13")]
    public async Task Confirm_AnOpenPlainContactRequestToTheSameListing_AndNoConfirmation_Is409ContactRequestOpen_AndStoresNothing()
    {
        _pair = [ContactFixture.PairRequest(TimeSpan.FromDays(1))];

        var result = await RunAsync();

        result.Code.ShouldBe(ResultCodes.ContactRequestOpen);
        _fixture.Added.ShouldBeEmpty();
        Stored.ShouldBeNull();
        _fixture.Queued.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-029/US-1/S6")]
    public async Task Confirm_AfterADecline_WithinTheCooldown_Is409ContactCooldown_WithTheEndTime()
    {
        var declined = Ended(ContactRequestStatus.Declined, closedAgo: TimeSpan.FromHours(2));
        _pair = [declined];

        var result = await RunAsync();

        result.Code.ShouldBe(ResultCodes.ContactCooldown);
        result.AvailableAgainAt.ShouldBe(declined.ClosedAt!.Value + TimeSpan.FromHours(24));
    }

    [Fact]
    [Trait("AC", "FEAT-029/US-1/S9")]
    public async Task Confirm_DailyLimitReached_Is429_AndTheLimitIsSharedWithTheListingContactFlow()
    {
        _fixture.Queries.Setup(q => q.GetUsageAsync(_me, It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new RequestUsage(10, _now.AddHours(-20)));

        var result = await RunAsync();

        result.Status.ShouldBe(ResultStatus.TooManyRequests);
        result.Code.ShouldBe(ResultCodes.ContactDailyLimit);
        result.RetryAfter.ShouldBe(TimeSpan.FromHours(4));
        result.AvailableAgainAt.ShouldBe(_now.AddHours(4));
        _fixture.Added.ShouldBeEmpty();
    }

    // ---- repeat (AC2) ----

    [Fact]
    [Trait("AC", "FEAT-029/US-1/S5")]
    public async Task Confirm_Repeat_WhileTheRequestIsOpen_Is200AlreadyConfirmed_WithTheFirstDate_AndWritesNothing()
    {
        var first = _now.AddDays(-2);
        _existing = MatchConfirmation.Create(_own.Id, _theirListing, MatchConfirmationKind.Chip, first);
        var open = ContactFixture.PairRequest(TimeSpan.FromDays(2), id: Guid.Parse("cccccccc-0000-0000-0000-0000000000cc"));
        _pair = [open];

        var result = await RunAsync();

        result.Status.ShouldBe(ResultStatus.Ok);
        result.Value.ShouldBe(new MatchConfirmationResult(MatchConfirmationStatus.AlreadyConfirmed, open.Id, first, null));
        _fixture.Added.ShouldBeEmpty();
        Stored.ShouldBeNull();
        _fixture.Queued.ShouldBeEmpty();
        _fixture.Journal.ShouldNotContain("save");
        _fixture.Journal.ShouldNotContain("usage");
        _fixture.Notifications.ShouldBe(0);
        _fixture.ExpiryNotifications.ShouldBe(0);
    }

    [Fact]
    [Trait("AC", "FEAT-029/US-1/S5")]
    public async Task Confirm_Repeat_AfterTheRequestWasAccepted_Is200AlreadyConfirmed()
    {
        _existing = MatchConfirmation.Create(_own.Id, _theirListing, MatchConfirmationKind.Chip, _now.AddDays(-4));
        _pair = [Ended(ContactRequestStatus.Accepted)];

        var result = await RunAsync();

        result.Status.ShouldBe(ResultStatus.Ok);
        result.Value.Status.ShouldBe(MatchConfirmationStatus.AlreadyConfirmed);
        result.Value.RequestId.ShouldBe(_pair[0].Id);
    }

    [Fact]
    [Trait("AC", "FEAT-029/US-1/S5")]
    public async Task Confirm_Repeat_WhenTheOtherPersonAcceptedMine_Is200_NotAConflict()
    {
        _existing = MatchConfirmation.Create(_own.Id, _theirListing, MatchConfirmationKind.Chip, _now.AddDays(-4));
        _reverse = [new ReverseRequestFact(_reverseRequest, ContactRequestStatus.Accepted, _now.AddDays(3))];

        var result = await RunAsync();

        result.Status.ShouldBe(ResultStatus.Ok);
        result.Value.RequestId.ShouldBe(_reverseRequest);
    }

    [Fact]
    [Trait("AC", "FEAT-029/US-1/S6")]
    public async Task Confirm_SendAgainAfterTheCooldown_AddsOnlyANewRequest_AndKeepsTheFirstFeedbackRow()
    {
        var first = _now.AddDays(-5);
        _existing = MatchConfirmation.Create(_own.Id, _theirListing, MatchConfirmationKind.Ai, first);
        _pair = [Ended(ContactRequestStatus.Declined, closedAgo: TimeSpan.FromHours(30))];
        using var collector = Collect(_fixture.Meters, "main.matches.confirmations");

        var result = await RunAsync();

        result.Status.ShouldBe(ResultStatus.Created);
        result.Value.ConfirmedAt.ShouldBe(first);
        _fixture.Added.ShouldHaveSingleItem();
        _fixture.Queued.ShouldHaveSingleItem();
        Stored.ShouldBeNull();
        _fixture.Journal.ShouldNotContain("confirmation-add");
        collector.GetMeasurementSnapshot().ShouldHaveSingleItem().Tags["outcome"].ShouldBe("resent");
    }

    [Fact]
    [Trait("AC", "FEAT-029/US-1/S6")]
    public async Task Confirm_AnOverdueOpenRequest_IsStoredAsExpired_AndTheNewRequestStillGoesThrough()
    {
        _existing = MatchConfirmation.Create(_own.Id, _theirListing, MatchConfirmationKind.Chip, _now.AddDays(-12));
        var overdue = ContactFixture.PairRequest(TimeSpan.FromDays(9), lifetime: TimeSpan.FromDays(7));
        _pair = [overdue];

        var result = await RunAsync();

        overdue.Status.ShouldBe(ContactRequestStatus.Expired);
        _fixture.Queued.Select(q => q.Kind).ShouldBe([EmailKind.ContactNotAccepted, EmailKind.ContactRequested]);
        _fixture.Journal.Count(entry => entry == "save").ShouldBe(2);
        result.Status.ShouldBe(ResultStatus.Created);
    }

    [Fact]
    [Trait("AC", "FEAT-029/US-3/S4")]
    public async Task Confirm_ARefusalThatStoredAnExpiry_StillCommitsItAndSignalsTheMail()
    {
        var overdue = ContactFixture.PairRequest(TimeSpan.FromDays(9), lifetime: TimeSpan.FromDays(7));
        _pair = [overdue, Ended(ContactRequestStatus.Declined, closedAgo: TimeSpan.FromHours(1))];

        var result = await RunAsync();

        result.Code.ShouldBe(ResultCodes.ContactCooldown);
        _fixture.Commits.ShouldBe(1);
        _fixture.Notifications.ShouldBe(1);
        _fixture.ExpiryNotifications.ShouldBe(0);
    }

    // ---- failures ----

    [Fact]
    [Trait("AC", "FEAT-029/NFR-Concurrency")]
    public async Task Confirm_UniqueViolation_WhenTheConfirmationRowExists_Is200AlreadyConfirmed()
    {
        _fixture.SaveFailure = new UniqueConstraintViolationException();
        var row = MatchConfirmation.Create(_own.Id, _theirListing, MatchConfirmationKind.Chip, _now.AddSeconds(-1));
        var reads = 0;
        _confirmations.Setup(c => c.GetAsync(_own.Id, _theirListing, It.IsAny<CancellationToken>()))
            .Returns(() => Task.FromResult(++reads == 1 ? null : row));

        var result = await RunAsync();

        result.Status.ShouldBe(ResultStatus.Ok);
        result.Value.Status.ShouldBe(MatchConfirmationStatus.AlreadyConfirmed);
        result.Value.ConfirmedAt.ShouldBe(row.ConfirmedAt);
    }

    [Fact]
    [Trait("AC", "FEAT-029/NFR-Concurrency")]
    public async Task Confirm_UniqueViolation_WithoutAConfirmationRow_Is409ContactRequestOpen()
    {
        _fixture.SaveFailure = new UniqueConstraintViolationException();

        var result = await RunAsync();

        result.Status.ShouldBe(ResultStatus.Conflict);
        result.Code.ShouldBe(ResultCodes.ContactRequestOpen);
    }

    [Fact]
    [Trait("AC", "FEAT-029/NFR-Concurrency")]
    public async Task Confirm_UniqueViolation_WithAnExistingRowAndAPlainOpenRequest_IsPinnedAs200AlreadyConfirmed_WithoutARequestId()
    {
        _existing = MatchConfirmation.Create(_own.Id, _theirListing, MatchConfirmationKind.Chip, _now.AddDays(-5));
        _pair = [Ended(ContactRequestStatus.Declined, closedAgo: TimeSpan.FromHours(30))];
        _fixture.SaveFailure = new UniqueConstraintViolationException();

        var result = await RunAsync();

        result.Status.ShouldBe(ResultStatus.Ok);
        result.Value.ShouldBe(new MatchConfirmationResult(MatchConfirmationStatus.AlreadyConfirmed, null, _existing.ConfirmedAt, null));
        _fixture.Notifications.ShouldBe(0);
    }

    [Fact]
    [Trait("AC", "FEAT-029/NFR-Observability")]
    public async Task Confirm_FailureBeforeTheTransaction_LogsDataAccessFailed_AndCountsTheRefusal()
    {
        using var refused = Collect(_fixture.Meters, "main.matches.confirm_refused");
        _chip.Setup(c => c.IsLiveChipMatchAsync(_own.Id, _theirListing, It.IsAny<CancellationToken>())).ThrowsAsync(new InvalidOperationException("db"));

        var result = await RunAsync();

        result.Code.ShouldBe(ResultCodes.DatabaseUnavailable);
        refused.GetMeasurementSnapshot().ShouldHaveSingleItem().Tags["code"].ShouldBe("database-unavailable");
        _logger.Collector.GetSnapshot().ShouldNotContain(record => record.Id.Id == 8813);
        _logger.Collector.GetSnapshot().ShouldContain(record => record.Id.Id == 8855);
    }

    [Fact]
    [Trait("AC", "FEAT-029/NFR-Concurrency")]
    public async Task Confirm_ConcurrentChange_Is409TryAgain()
    {
        _fixture.SaveFailure = new ListingConcurrencyException();

        var result = await RunAsync();

        result.Code.ShouldBe(ResultCodes.TryAgain);
    }

    [Fact]
    [Trait("AC", "FEAT-029/NFR-Availability")]
    public async Task Confirm_OtherDatabaseFailure_Is503()
    {
        _fixture.SaveFailure = new InvalidOperationException("db down");

        var result = await RunAsync();

        result.Status.ShouldBe(ResultStatus.Unavailable);
        result.Code.ShouldBe(ResultCodes.DatabaseUnavailable);
        _fixture.Notifications.ShouldBe(0);
    }

    [Fact]
    public async Task Confirm_Cancellation_Propagates()
    {
        _fixture.UnitOfWork.Setup(u => u.RunAsync(It.IsAny<Func<CancellationToken, Task<bool>>>(), It.IsAny<CancellationToken>())).ThrowsAsync(new OperationCanceledException());

        await Should.ThrowAsync<OperationCanceledException>(async () => await RunAsync());
    }

    [Fact]
    public async Task Confirm_NullCommand_Throws() =>
        await Should.ThrowAsync<ArgumentNullException>(async () => await Handler().HandleAsync(null!, Ct));

    // ---- observability ----

    [Fact]
    [Trait("AC", "FEAT-029/NFR-Observability")]
    public async Task Confirm_Success_CountsTheConfirmationAndTheRequestWithCodesOnly_AndLogsIdsOnly()
    {
        using var confirmations = Collect(_fixture.Meters, "main.matches.confirmations");
        using var created = Collect(_fixture.Meters, "main.contact_requests.created");

        await RunAsync();

        var tags = confirmations.GetMeasurementSnapshot().ShouldHaveSingleItem().Tags;
        (tags["kind"], tags["outcome"]).ShouldBe(("chip", "stored"));
        created.GetMeasurementSnapshot().ShouldHaveSingleItem().Tags["origin"].ShouldBe("match");
        var record = _logger.Collector.GetSnapshot().Single(r => r.Id.Id == 8854);
        record.Message.ShouldNotContain(ContactFixture.RequesterEmail);
        record.Message.ShouldContain(_own.Id.ToString());
        record.Message.ShouldContain(_theirListing.ToString());
    }

    [Fact]
    [Trait("AC", "FEAT-029/NFR-Observability")]
    public async Task Confirm_Refusal_CountsTheCode_AndLogsTheUserAndTheCodeOnly()
    {
        _pair = [Ended(ContactRequestStatus.Declined, closedAgo: TimeSpan.FromHours(1))];
        using var refused = Collect(_fixture.Meters, "main.matches.confirm_refused");

        await RunAsync();

        refused.GetMeasurementSnapshot().ShouldHaveSingleItem().Tags["code"].ShouldBe("contact-cooldown");
        var record = _logger.Collector.GetSnapshot().Single(r => r.Id.Id == 8855);
        record.Message.ShouldBe($"Match confirmation by {_me} refused (contact-cooldown).");
    }

    [Fact]
    [Trait("AC", "FEAT-029/NFR-Observability")]
    public async Task Confirm_Repeat_CountsRepeat_AndLogsAtDebug()
    {
        _existing = MatchConfirmation.Create(_own.Id, _theirListing, MatchConfirmationKind.Chip, _now.AddDays(-2));
        _pair = [ContactFixture.PairRequest(TimeSpan.FromDays(2))];
        using var confirmations = Collect(_fixture.Meters, "main.matches.confirmations");

        await RunAsync();

        confirmations.GetMeasurementSnapshot().ShouldHaveSingleItem().Tags["outcome"].ShouldBe("repeat");
        _logger.Collector.GetSnapshot().Single(r => r.Id.Id == 8856).Level.ShouldBe(LogLevel.Debug);
    }
}
