using Main.Application.Abstractions;
using Main.Application.ContactRequests;
using Main.Application.ContactRequests.Withdraw;
using Main.Application.Results;
using Main.Domain.ContactRequests;
using Main.Domain.Email;
using Main.UnitTests.TestSupport;
using Microsoft.Extensions.Logging.Testing;
using Moq;

namespace Main.UnitTests.ContactRequests;

/// <summary>Withdrawing a request (FEAT-011 T15, A5): requester only, idempotent, no mail to the author, cool-down starts.</summary>
public sealed class WithdrawHandlerTests : IDisposable
{
    private readonly ContactFixture _fixture = new();
    private readonly FakeLogger<WithdrawContactRequestHandler> _logger = new();

    public void Dispose() => _fixture.Dispose();

    private WithdrawContactRequestHandler Handler() => new(
        _fixture.UnitOfWork.Object,
        _fixture.Requests.Object,
        _fixture.Queries.Object,
        _fixture.Mails.Object,
        _fixture.Signal.Object,
        _fixture.Time,
        _fixture.Metrics,
        _logger);

    private ContactRequest Stored(Action<ContactRequest, DateTimeOffset>? end = null, TimeSpan? age = null)
    {
        var request = ContactFixture.PairRequest(age ?? TimeSpan.FromHours(2), end, ContactFixture.NewRequestId);
        _fixture.WithTransaction();
        _fixture.Queries.Setup(q => q.IsAccountErasedAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(false);
        _fixture.Requests.Setup(r => r.GetForUpdateAsync(ContactFixture.NewRequestId, It.IsAny<CancellationToken>())).ReturnsAsync(request);
        return request;
    }

    private Task<OperationResult<ContactAnswer>> WithdrawAsync(Guid? user = null) =>
        Handler().HandleAsync(new WithdrawContactRequestCommand(user ?? ContactFixture.Requester, ContactFixture.NewRequestId), TestContext.Current.CancellationToken);

    [Fact]
    [Trait("AC", "FEAT-011/US-1")]
    public async Task Withdraw_ByTheRequester_CancelsAnOpenRequest_AndStartsTheCooldown()
    {
        var request = Stored();

        var result = await WithdrawAsync();

        result.Value.ShouldBe(new ContactAnswer(ContactStatusView.Withdrawn, true, null));
        request.Status.ShouldBe(ContactRequestStatus.Cancelled);
        request.CancelReason.ShouldBe(CancelReason.Withdrawn);
        request.ClosedAt.ShouldBe(ContactFixture.Now);
        _fixture.Journal.ShouldBe(["save", "commit"]);
        _fixture.Commits.ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-1")]
    public async Task Withdraw_SendsNoMailToTheAuthor_AndDoesNotWakeTheDispatcher()
    {
        Stored();

        await WithdrawAsync();

        _fixture.Queued.ShouldBeEmpty();
        _fixture.Notifications.ShouldBe(0);
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-1")]
    public async Task Withdraw_ASecondCall_IsAQuietNoOp_WithTheCurrentStatus()
    {
        Stored(end: (request, _) => request.Withdraw(ContactFixture.Now.AddMinutes(-1)));

        var result = await WithdrawAsync();

        result.Value.ShouldBe(new ContactAnswer(ContactStatusView.Withdrawn, false, null));
        _fixture.Journal.ShouldBe(["rollback"]);
        _fixture.Commits.ShouldBe(0);
    }

    [Theory]
    [InlineData("accepted", ContactStatusView.Accepted)]
    [InlineData("declined", ContactStatusView.NotAccepted)]
    [Trait("AC", "FEAT-011/US-2")]
    public async Task Withdraw_AnAnsweredRequest_ChangesNothing_AndTheRequesterSeesHisWords(string how, ContactStatusView expected)
    {
        var request = Stored(end: (r, created) =>
        {
            if (how == "accepted")
            {
                r.Accept(created.AddMinutes(30));
            }
            else
            {
                r.Decline(created.AddMinutes(30));
            }
        });

        _fixture.Queries.Setup(q => q.GetEmailDeliveryAsync(It.IsAny<IReadOnlyCollection<Guid>>(), ContactFixture.Requester, It.IsAny<CancellationToken>()))
            .ReturnsAsync((IReadOnlyCollection<Guid> ids, Guid _, CancellationToken _) => ids.ToDictionary(id => id, _ => EmailDeliveryState.Failed));

        var result = await WithdrawAsync();

        // An accepted request cannot be withdrawn; the answer says how the caller's own e-mail is doing (and nothing about the other party's).
        result.Value.ShouldBe(new ContactAnswer(expected, false, how == "accepted" ? EmailDeliveryState.Failed : null));
        request.Status.ShouldBe(how == "accepted" ? ContactRequestStatus.Accepted : ContactRequestStatus.Declined);
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-2")]
    public async Task Withdraw_ByTheAuthor_Is404_AndNothingChanges()
    {
        var request = Stored();

        var result = await WithdrawAsync(ContactFixture.Author);

        (result.Status, result.Code).ShouldBe((ResultStatus.NotFound, "contact-request-not-found"));
        request.Status.ShouldBe(ContactRequestStatus.Open);
        _fixture.Commits.ShouldBe(0);
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-2")]
    public async Task Withdraw_ByAnyoneElse_IsTheSame404()
    {
        Stored();

        var result = await WithdrawAsync(ContactFixture.Stranger);

        (result.Status, result.Code).ShouldBe((ResultStatus.NotFound, "contact-request-not-found"));
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-2")]
    public async Task Withdraw_AnUnknownRequest_IsTheSame404()
    {
        _fixture.WithTransaction();
        _fixture.Queries.Setup(q => q.IsAccountErasedAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(false);
        _fixture.Requests.Setup(r => r.GetForUpdateAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync((ContactRequest?)null);

        var result = await WithdrawAsync();

        (result.Status, result.Code).ShouldBe((ResultStatus.NotFound, "contact-request-not-found"));
    }

    [Fact]
    [Trait("AC", "FEAT-011/BR-5")]
    public async Task Withdraw_AnOverdueRequest_IsStoredAsExpiredWithItsMail_AndReportedAsNotAccepted()
    {
        var request = Stored(age: TimeSpan.FromDays(8));

        var result = await WithdrawAsync();

        result.Value.ShouldBe(new ContactAnswer(ContactStatusView.NotAccepted, false, null));
        request.Status.ShouldBe(ContactRequestStatus.Expired);
        _fixture.Queued.ShouldHaveSingleItem().ShouldBe((EmailKind.ContactNotAccepted, ContactFixture.Requester, null, ContactFixture.NewRequestId, ContactFixture.Now));
        _fixture.Notifications.ShouldBe(1);
        _fixture.Commits.ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-4")]
    public async Task Withdraw_ByAnErasedAccount_Is401()
    {
        Stored();
        _fixture.Queries.Setup(q => q.IsAccountErasedAsync(ContactFixture.Requester, It.IsAny<CancellationToken>())).ReturnsAsync(true);

        var result = await WithdrawAsync();

        (result.Status, result.Code).ShouldBe((ResultStatus.Unauthorized, "account-deleted"));
        _fixture.Commits.ShouldBe(0);
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-2")]
    public async Task Withdraw_WhenTheSaveLosesARace_ReadsAgainAndReportsTheFinalState()
    {
        Stored();
        var reads = 0;
        _fixture.Requests.Setup(r => r.GetForUpdateAsync(ContactFixture.NewRequestId, It.IsAny<CancellationToken>())).Returns(() =>
        {
            reads++;

            // First read: still Open. After the lost race the fresh read finds the author's decline.
            return Task.FromResult<ContactRequest?>(ContactFixture.PairRequest(
                TimeSpan.FromHours(2),
                reads == 1 ? null : (request, created) => request.Decline(created.AddMinutes(30)),
                ContactFixture.NewRequestId));
        });
        _fixture.UnitOfWork.Setup(u => u.SaveChangesAsync(It.IsAny<CancellationToken>())).Returns(() =>
            reads == 1 ? Task.FromException(new ListingConcurrencyException()) : Task.CompletedTask);

        var result = await WithdrawAsync();

        result.Value.ShouldBe(new ContactAnswer(ContactStatusView.NotAccepted, false, null));
        reads.ShouldBe(2);
    }

    [Fact]
    public async Task Withdraw_WhenTheRaceRepeats_AsksToTryAgain()
    {
        Stored();
        _fixture.Requests.Setup(r => r.GetForUpdateAsync(ContactFixture.NewRequestId, It.IsAny<CancellationToken>()))
            .Returns(() => Task.FromResult<ContactRequest?>(ContactFixture.PairRequest(TimeSpan.FromHours(2), null, ContactFixture.NewRequestId)));
        _fixture.UnitOfWork.Setup(u => u.SaveChangesAsync(It.IsAny<CancellationToken>())).Returns(Task.FromException(new ListingConcurrencyException()));

        var result = await WithdrawAsync();

        (result.Status, result.Code).ShouldBe((ResultStatus.Conflict, "try-again"));
    }

    [Fact]
    public async Task Withdraw_WhenTheDatabaseFails_Is503_AndLogsNoPersonalData()
    {
        Stored();
        _fixture.SaveFailure = new InvalidOperationException("secret@example.com");

        var result = await WithdrawAsync();

        (result.Status, result.Code).ShouldBe((ResultStatus.Unavailable, "database-unavailable"));
        string.Join('\n', _logger.Collector.GetSnapshot().Select(record => record.Message)).ShouldNotContain("@");
    }

    [Fact]
    public async Task Withdraw_LogsIdsOnly_AndCountsTheCancellation()
    {
        Stored();
        using var cancelled = new Microsoft.Extensions.Diagnostics.Metrics.Testing.MetricCollector<long>(_fixture.Meters, "AIAnimalFind.Main", "main.contact_requests.cancelled");

        await WithdrawAsync();

        _logger.Collector.GetSnapshot().Single().Id.Id.ShouldBe(8815);
        cancelled.GetMeasurementSnapshot().Single().Tags["reason"].ShouldBe("Withdrawn");
    }
}
