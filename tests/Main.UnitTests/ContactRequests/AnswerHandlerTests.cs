using Main.Application.Abstractions;
using Main.Application.ContactRequests;
using Main.Application.ContactRequests.Answer;
using Main.Application.Results;
using Main.Domain.Authors;
using Main.Domain.ContactRequests;
using Main.Domain.Email;
using Main.UnitTests.TestSupport;
using Microsoft.Extensions.Logging.Testing;
using Moq;

namespace Main.UnitTests.ContactRequests;

/// <summary>Accept and decline (FEAT-011 T22, US-2): author only, one conditional statement, final and idempotent, the safety net.</summary>
public sealed class AnswerHandlerTests : IDisposable
{
    private static readonly Guid _id = ContactFixture.NewRequestId;
    private static readonly string _authorEmail = "author.private@example.com";

    private readonly ContactFixture _fixture = new();
    private readonly FakeLogger<AnswerContactRequestHandler> _logger = new();
    private readonly List<DateTimeOffset> _acceptedAt = [];
    private readonly List<(CancelReason Reason, DateTimeOffset At)> _cancelled = [];
    private readonly List<string> _calls = [];

    public void Dispose() => _fixture.Dispose();

    private AnswerContactRequestHandler Handler() => new(
        _fixture.UnitOfWork.Object,
        _fixture.Requests.Object,
        _fixture.Queries.Object,
        _fixture.Authors.Object,
        _fixture.Mails.Object,
        _fixture.Signal.Object,
        _fixture.Time,
        _fixture.Metrics,
        _logger);

    private static ContactRequestHeader Header(
        ContactRequestStatus status = ContactRequestStatus.Open,
        TimeSpan? expiresIn = null,
        CancelReason? reason = null,
        Guid? author = null) =>
        new(_id, author ?? ContactFixture.Author, ContactFixture.Requester, ContactFixture.Target, status, reason, ContactFixture.Now + (expiresIn ?? TimeSpan.FromDays(3)), null);

    /// <summary>Wires the transaction and the header the handler reads first and (after a refused statement) again.</summary>
    private void Stored(ContactRequestHeader? first, params ContactRequestHeader?[] later)
    {
        ContactRequestHeader?[] reads = [first, .. later];
        var index = 0;
        _fixture.WithTransaction();
        _fixture.Queries.Setup(q => q.IsAccountErasedAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(false);
        _fixture.Requests.Setup(r => r.GetHeaderAsync(_id, It.IsAny<CancellationToken>()))
            .Returns(() => Task.FromResult(reads[Math.Min(index++, reads.Length - 1)]));
        _fixture.Requests.Setup(r => r.TryAcceptAsync(_id, It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .Returns<Guid, DateTimeOffset, CancellationToken>((_, at, _) =>
            {
                _calls.Add("accept");
                _acceptedAt.Add(at);
                return Task.FromResult(AcceptWins);
            });
        _fixture.Requests.Setup(r => r.TryDeclineAsync(_id, It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                _calls.Add("decline");
                return Task.FromResult(DeclineWins);
            });
        _fixture.Requests.Setup(r => r.TryExpireAsync(_id, It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                _calls.Add("expire");
                return Task.FromResult(ExpireWins);
            });
        _fixture.Requests.Setup(r => r.TryCancelAsync(_id, It.IsAny<CancelReason>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .Returns<Guid, CancelReason, DateTimeOffset, CancellationToken>((_, reason, at, _) =>
            {
                _calls.Add("cancel");
                _cancelled.Add((reason, at));
                return Task.FromResult(CancelWins);
            });
        _fixture.Queries.Setup(q => q.GetEmailDeliveryAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((IReadOnlyCollection<Guid> ids, Guid _, CancellationToken _) => ids.ToDictionary(id => id, _ => Delivery));
    }

    private bool AcceptWins { get; set; } = true;

    private bool DeclineWins { get; set; } = true;

    private bool ExpireWins { get; set; } = true;

    private bool CancelWins { get; set; } = true;

    private EmailDeliveryState Delivery { get; set; } = EmailDeliveryState.Pending;

    private void Available(params Guid[] ids) =>
        _fixture.Queries.Setup(q => q.GetAvailableListingIdsAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((IReadOnlyCollection<Guid> asked, CancellationToken _) => (IReadOnlySet<Guid>)asked.Where(ids.Contains).ToHashSet());

    private void Attached(params Guid[] ids) =>
        _fixture.Requests.Setup(r => r.GetAttachedListingIdsAsync(_id, It.IsAny<CancellationToken>())).ReturnsAsync(ids);

    private Task<OperationResult<ContactAnswer>> AcceptAsync(Guid? user = null) =>
        Handler().HandleAsync(ContactAnswerKind.Accept, user ?? ContactFixture.Author, _authorEmail, _id, TestContext.Current.CancellationToken);

    private Task<OperationResult<ContactAnswer>> DeclineAsync(Guid? user = null) =>
        Handler().HandleAsync(ContactAnswerKind.Decline, user ?? ContactFixture.Author, null, _id, TestContext.Current.CancellationToken);

    [Fact]
    [Trait("AC", "FEAT-011/US-2")]
    public async Task Accept_ByTheAuthor_StoresTheConsentTime_AndQueuesExactlyTwoMailsOnePerParty()
    {
        Stored(Header());

        var result = await AcceptAsync();

        result.Value.ShouldBe(new ContactAnswer(ContactStatusView.Accepted, true, EmailDeliveryState.Pending));
        _acceptedAt.ShouldBe([ContactFixture.Now]);
        _fixture.Queued.Count.ShouldBe(2);
        _fixture.Queued.ShouldContain((EmailKind.ContactAccepted, ContactFixture.Author, (Guid?)ContactFixture.Requester, (Guid?)_id, ContactFixture.Now));
        _fixture.Queued.ShouldContain((EmailKind.ContactAccepted, ContactFixture.Requester, (Guid?)ContactFixture.Author, (Guid?)_id, ContactFixture.Now));
        _fixture.Commits.ShouldBe(1);
        _fixture.Notifications.ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-2")]
    public async Task Accept_RefreshesTheAuthorsAddressFromTheTokenBeforeTheStatement()
    {
        Stored(Header());

        await AcceptAsync();

        _fixture.Authors.Verify(a => a.UpsertAsync(ContactFixture.Author, _authorEmail, ContactFixture.Now, It.IsAny<CancellationToken>()), Times.Once);
        _fixture.Journal.ShouldBe(["upsert", "mail:ContactAccepted", "mail:ContactAccepted", "save", "commit"]);
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-2")]
    public async Task Decline_ByTheAuthor_ClosesTheRequest_AndQueuesOneNotAcceptedMailToTheRequester()
    {
        Stored(Header());

        var result = await DeclineAsync();

        result.Value.ShouldBe(new ContactAnswer(ContactStatusView.Declined, true, null));
        _fixture.Queued.ShouldBe([(EmailKind.ContactNotAccepted, ContactFixture.Requester, null, _id, ContactFixture.Now)]);
        _calls.ShouldBe(["decline"]);
        _fixture.Journal.ShouldBe(["mail:ContactNotAccepted", "save", "commit"]);
        _fixture.Notifications.ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-2")]
    public async Task Accept_LostRaceToAnotherTab_ReadsAgain_AnswersChangedFalse_AndQueuesNothing()
    {
        AcceptWins = false;
        Delivery = EmailDeliveryState.Pending;
        Stored(Header(), Header(ContactRequestStatus.Accepted));
        Available(ContactFixture.Target);

        var result = await AcceptAsync();

        result.Value.ShouldBe(new ContactAnswer(ContactStatusView.Accepted, false, EmailDeliveryState.Pending));
        _fixture.Queued.ShouldBeEmpty();
        _fixture.Commits.ShouldBe(0);
        _fixture.Notifications.ShouldBe(0);
        _calls.ShouldBe(["accept"]);
    }

    [Theory]
    [InlineData(ContactRequestStatus.Accepted, ContactStatusView.Accepted)]
    [InlineData(ContactRequestStatus.Declined, ContactStatusView.Declined)]
    [InlineData(ContactRequestStatus.Expired, ContactStatusView.Expired)]
    [InlineData(ContactRequestStatus.Cancelled, ContactStatusView.Cancelled)]
    [Trait("AC", "FEAT-011/US-2")]
    public async Task Accept_OrDecline_OfAnAnsweredRequest_IsFinal_ChangedFalse_AndNoStatementOrMail(ContactRequestStatus stored, ContactStatusView shown)
    {
        Stored(Header(stored));

        var accept = await AcceptAsync();
        var decline = await DeclineAsync();

        accept.Value.Status.ShouldBe(shown);
        accept.Value.Changed.ShouldBeFalse();
        decline.Value.Status.ShouldBe(shown);
        decline.Value.Changed.ShouldBeFalse();
        _calls.ShouldBeEmpty();
        _fixture.Queued.ShouldBeEmpty();
        _fixture.Commits.ShouldBe(0);
        _fixture.Notifications.ShouldBe(0);
    }

    [Theory]
    [InlineData(EmailDeliveryState.Pending)]
    [InlineData(EmailDeliveryState.Sent)]
    [InlineData(EmailDeliveryState.Failed)]
    [Trait("AC", "FEAT-011/US-2")]
    public async Task Accept_OfAnAcceptedRequest_ReportsTheCallersOwnDeliveryState(EmailDeliveryState state)
    {
        Delivery = state;
        Stored(Header(ContactRequestStatus.Accepted));

        var result = await AcceptAsync();

        result.Value.ShouldBe(new ContactAnswer(ContactStatusView.Accepted, false, state));
        _fixture.Queries.Verify(q => q.GetEmailDeliveryAsync(It.Is<IReadOnlyCollection<Guid>>(ids => ids.Single() == _id), ContactFixture.Author, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [InlineData(ContactAnswerKind.Accept)]
    [InlineData(ContactAnswerKind.Decline)]
    [Trait("AC", "FEAT-011/BR-5")]
    public async Task Answer_AfterTheExpiryMinute_StoresExpired_WithTheNotAcceptedMail_AndNeverAccepts(ContactAnswerKind kind)
    {
        Stored(Header(expiresIn: TimeSpan.Zero), Header(ContactRequestStatus.Expired));

        var result = await Handler().HandleAsync(kind, ContactFixture.Author, _authorEmail, _id, TestContext.Current.CancellationToken);

        result.Value.ShouldBe(new ContactAnswer(ContactStatusView.Expired, false, null));
        _calls.ShouldBe(["expire"]);
        _fixture.Queued.ShouldBe([(EmailKind.ContactNotAccepted, ContactFixture.Requester, null, _id, ContactFixture.Now)]);
        _fixture.Commits.ShouldBe(1);
        _fixture.Notifications.ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-011/BR-5")]
    public async Task Answer_AfterTheExpiry_WhenTheWorkerStoredItFirst_QueuesNoSecondMail()
    {
        ExpireWins = false;
        Stored(Header(expiresIn: -TimeSpan.FromMinutes(1)), Header(ContactRequestStatus.Expired));

        var result = await DeclineAsync();

        result.Value.ShouldBe(new ContactAnswer(ContactStatusView.Expired, false, null));
        _fixture.Queued.ShouldBeEmpty();
        _fixture.Commits.ShouldBe(0);
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-2")]
    public async Task Accept_WhenTheTargetLeftActive_CancelsTheRequest_MailsTheRequester_AndAnswersAsForAnEndedRequest()
    {
        AcceptWins = false;
        Stored(Header(), Header(), Header(ContactRequestStatus.Cancelled, reason: CancelReason.TargetUnavailable));
        Available();

        var result = await AcceptAsync();

        result.Value.ShouldBe(new ContactAnswer(ContactStatusView.Cancelled, false, null));
        _cancelled.ShouldBe([(CancelReason.TargetUnavailable, ContactFixture.Now)]);
        _fixture.Queued.ShouldBe([(EmailKind.ContactNotAccepted, ContactFixture.Requester, null, _id, ContactFixture.Now)]);
        _fixture.Commits.ShouldBe(1);
        _fixture.Notifications.ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-2")]
    public async Task Accept_WhenNoAttachedListingIsActive_CancelsWithAttachmentsUnavailable()
    {
        AcceptWins = false;
        Stored(Header(), Header(), Header(ContactRequestStatus.Cancelled, reason: CancelReason.AttachmentsUnavailable));
        Available(ContactFixture.Target);
        Attached(ContactFixture.Own1, ContactFixture.Own2);

        var result = await AcceptAsync();

        result.Value.ShouldBe(new ContactAnswer(ContactStatusView.Cancelled, false, null));
        _cancelled.ShouldBe([(CancelReason.AttachmentsUnavailable, ContactFixture.Now)]);
        _fixture.Queued.Single().Kind.ShouldBe(EmailKind.ContactNotAccepted);
        _fixture.Commits.ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-2")]
    public async Task Accept_WhenTheCancelStatementLosesARace_QueuesNoMail()
    {
        AcceptWins = false;
        CancelWins = false;
        Stored(Header(), Header(), Header(ContactRequestStatus.Declined));
        Available();

        var result = await AcceptAsync();

        result.Value.ShouldBe(new ContactAnswer(ContactStatusView.Declined, false, null));
        _fixture.Queued.ShouldBeEmpty();
        _fixture.Commits.ShouldBe(0);
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-2")]
    public async Task Accept_WhenTheStatementFailedButEverythingIsActive_RetriesOnce_ThenAsksToTryAgain()
    {
        AcceptWins = false;
        Stored(Header());
        Available(ContactFixture.Target, ContactFixture.Own1);
        Attached(ContactFixture.Own1);

        var result = await AcceptAsync();

        (result.Status, result.Code).ShouldBe((ResultStatus.Conflict, "try-again"));
        _calls.Count(call => call == "accept").ShouldBe(2);
        _fixture.Queued.ShouldBeEmpty();
        _fixture.Commits.ShouldBe(0);
    }

    [Theory]
    [InlineData("requester")]
    [InlineData("stranger")]
    [Trait("AC", "FEAT-011/US-2")]
    public async Task Answer_ByTheRequesterOrAStranger_Is404_AndNothingIsWritten(string who)
    {
        Stored(Header());
        var user = who == "requester" ? ContactFixture.Requester : ContactFixture.Stranger;

        var accept = await AcceptAsync(user);
        var decline = await DeclineAsync(user);

        foreach (var result in new[] { accept, decline })
        {
            (result.Status, result.Code).ShouldBe((ResultStatus.NotFound, "contact-request-not-found"));
        }

        _calls.ShouldBeEmpty();
        _fixture.Queued.ShouldBeEmpty();
        _fixture.Commits.ShouldBe(0);
        _fixture.Authors.Verify(a => a.UpsertAsync(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-2")]
    public async Task Answer_ByTheRequester_OfAnOverdueRequest_DoesNotMaterialiseTheExpiry()
    {
        Stored(Header(expiresIn: -TimeSpan.FromHours(1)));

        var result = await DeclineAsync(ContactFixture.Requester);

        result.Status.ShouldBe(ResultStatus.NotFound);
        _calls.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-2")]
    public async Task Answer_OfAnUnknownRequest_IsTheSame404()
    {
        Stored(null);

        var result = await AcceptAsync();

        (result.Status, result.Code).ShouldBe((ResultStatus.NotFound, "contact-request-not-found"));
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-4")]
    public async Task Answer_ByAnErasedAccount_Is401AccountDeleted_AndNothingIsRead()
    {
        _fixture.WithTransaction();
        _fixture.Queries.Setup(q => q.IsAccountErasedAsync(ContactFixture.Author, It.IsAny<CancellationToken>())).ReturnsAsync(true);

        var accept = await AcceptAsync();
        var decline = await DeclineAsync();

        foreach (var result in new[] { accept, decline })
        {
            (result.Status, result.Code).ShouldBe((ResultStatus.Unauthorized, "account-deleted"));
        }

        _fixture.Requests.Verify(r => r.GetHeaderAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-4")]
    public async Task Accept_WhenTheAccountIsErasedBetweenTheCheckAndTheRefresh_Is401AccountDeleted()
    {
        Stored(Header());
        _fixture.UpsertFailure = new AccountErasedException();

        var result = await AcceptAsync();

        (result.Status, result.Code).ShouldBe((ResultStatus.Unauthorized, "account-deleted"));
        _calls.ShouldBeEmpty();
        _fixture.Queued.ShouldBeEmpty();
    }

    [Fact]
    public async Task Answer_WhenTheDatabaseFails_Is503_WithoutALeakInTheLog()
    {
        _fixture.WithTransaction();
        _fixture.Queries.Setup(q => q.IsAccountErasedAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ThrowsAsync(new InvalidOperationException(_authorEmail));

        var result = await AcceptAsync();

        (result.Status, result.Code).ShouldBe((ResultStatus.Unavailable, "database-unavailable"));
        _logger.Collector.GetSnapshot().ShouldAllBe(record => !record.Message.Contains(_authorEmail, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Accept_WithoutTheTokenAddress_IsAProgrammingError()
    {
        Stored(Header());

        await Should.ThrowAsync<ArgumentException>(() => Handler().HandleAsync(ContactAnswerKind.Accept, ContactFixture.Author, " ", _id, TestContext.Current.CancellationToken));
    }

    [Fact]
    public void TheAcceptCommand_HidesTheAddressInToString()
    {
        new AcceptContactRequestCommand(ContactFixture.Author, _authorEmail, _id).ToString().ShouldNotContain("author.private");
    }

    [Fact]
    public async Task Accept_ThroughTheCommandHandlers_PassesTheKindAndTheToken()
    {
        Stored(Header());
        var accept = new AcceptContactRequestHandler(Handler());
        var decline = new DeclineContactRequestHandler(Handler());

        var accepted = await accept.HandleAsync(new AcceptContactRequestCommand(ContactFixture.Author, _authorEmail, _id), TestContext.Current.CancellationToken);
        var declinedAfter = await decline.HandleAsync(new DeclineContactRequestCommand(ContactFixture.Author, _id), TestContext.Current.CancellationToken);

        accepted.Value.Changed.ShouldBeTrue();
        declinedAfter.Value.Changed.ShouldBeTrue();
    }
}
