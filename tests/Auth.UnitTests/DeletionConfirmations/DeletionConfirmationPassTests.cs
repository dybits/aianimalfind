using AIAnimalFind.Email;
using Auth.Infrastructure.Audit;
using Auth.Infrastructure.DeletionConfirmations;
using Auth.UnitTests.TestSupport;
using Microsoft.Extensions.Diagnostics.Metrics.Testing;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace Auth.UnitTests.DeletionConfirmations;

/// <summary>
/// One pass of the deletion confirmation dispatcher (FEAT-012 T7): hard stop first, the send budget (1 per minute, 2 per hour), every outcome of
/// the sender, leases and the privacy of logs and metrics. Strict mocks for the store and the sender; a fake clock; no database, no network.
/// </summary>
public sealed class DeletionConfirmationPassTests : IDisposable
{
    private const string Address = "secret.person@example.test";

    private static readonly string[] _counterNames = ["sent", "rejected", "throttled", "given_up", "captured"];

    private static readonly Guid _a = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001");
    private static readonly Guid _b = Guid.Parse("bbbbbbbb-0000-0000-0000-000000000002");
    private static readonly Guid _c = Guid.Parse("cccccccc-0000-0000-0000-000000000003");

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 11, 1, 12, 0, 0, TimeSpan.Zero));
    private readonly Mock<IDeletionConfirmationStore> _store = new(MockBehavior.Strict);
    private readonly Mock<IEmailSender> _sender = new(MockBehavior.Strict);
    private readonly AuditHarness _audit = new();
    private readonly FakeSendBudget _sendBudget = new();
    private readonly FakeEmailSendLog _sendLog = new();
    private readonly DeletionConfirmationOptions _options = new();
    private readonly EmailSendBudgetOptions _budget = new() { MaxPerMinute = 1, MaxPerHour = 2 };
    private readonly EmailSendThrottle _throttle;
    private readonly List<string> _journal = [];

    public DeletionConfirmationPassTests() => _throttle = new EmailSendThrottle(Options.Create(_budget));

    public void Dispose() => _audit.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private DateTimeOffset Now => _time.GetUtcNow();

    private DeletionConfirmationPass Pass() => new(
        _store.Object,
        _sender.Object,
        _throttle,
        _sendBudget,
        _sendLog,
        Options.Create(_options),
        _time,
        _audit.Audit,
        _audit.LoggerFactory.CreateLogger<DeletionConfirmationPass>());

    private DueConfirmation Row(Guid user, int attempts = 0, TimeSpan? completedAgo = null, TimeSpan? deleteIn = null, string address = Address) => new()
    {
        UserId = user,
        Email = address,
        MessageId = Guid.Parse($"{user.ToString("N")[..8]}-1111-1111-1111-111111111111"),
        ErasureCompletedAt = Now - (completedAgo ?? TimeSpan.FromMinutes(2)),
        Attempts = attempts,
        DeleteBy = Now + (deleteIn ?? TimeSpan.FromHours(20)),
        LeaseUntil = Now + TimeSpan.FromMinutes(15),
    };

    private void NothingExpired() =>
        _store.Setup(s => s.DeleteExpiredAsync(It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .Callback(() => _journal.Add("hard-stop"))
            .ReturnsAsync([]);

    private void Claims(params DueConfirmation[] rows) =>
        _store.Setup(s => s.ClaimDueAsync(It.IsAny<DateTimeOffset>(), _options.LeaseDuration, It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .Callback(() => _journal.Add("claim"))
            .ReturnsAsync(rows);

    private void SummaryIs(int due = 0, int waiting = 0, DateTimeOffset? oldest = null, DateTimeOffset? earliestDue = null, DateTimeOffset? earliestStop = null) =>
        _store.Setup(s => s.GetSummaryAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new ConfirmationSummary(due, waiting, oldest, earliestDue, earliestStop));

    private void SenderReturns(EmailSendResult result, List<EmailMessage>? sent = null) =>
        _sender.Setup(s => s.SendAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .Callback((EmailMessage message, CancellationToken _) =>
            {
                _journal.Add("send");
                sent?.Add(message);
            })
            .ReturnsAsync(result);

    private void CompleteSucceeds(Guid user, DateTimeOffset lease, bool applied = true) =>
        _store.Setup(s => s.CompleteAsync(user, lease, It.IsAny<CancellationToken>())).Callback(() => _journal.Add("complete")).ReturnsAsync(applied);

    // ---- Sent ----------------------------------------------------------------------------------------------------------------

    [Fact]
    [Trait("AC", "FEAT-012/US-1/S1")]
    public async Task Pass_Sent_SendsOneMessageWithTheRowsMessageId_DeletesTheRow_AndLogs1701()
    {
        var row = Row(_a, attempts: 1, completedAgo: TimeSpan.FromMinutes(7));
        NothingExpired();
        Claims(row);
        var sent = new List<EmailMessage>();
        SenderReturns(EmailSendResult.Sent(), sent);
        CompleteSucceeds(_a, row.LeaseUntil);
        SummaryIs();
        using var sentCounter = _audit.Collect("auth.deletion_confirmation.sent");

        var next = await Pass().RunPassAsync(Ct);

        next.ShouldBeNull("the table is empty after the send");
        var message = sent.ShouldHaveSingleItem();
        message.MessageId.ShouldBe(row.MessageId);
        message.To.ShouldBe(Address);
        message.Subject.ShouldBe("Your AIAnimalFind account was deleted");
        message.Html.ShouldBeNull();
        message.Text.ShouldContain($"Completed: {row.ErasureCompletedAt:yyyy-MM-dd HH:mm} UTC");
        _journal.ShouldBe(["hard-stop", "claim", "send", "complete"], "the hard stop runs first and the row is deleted after the provider accepted");
        var log = _audit.Logs.GetSnapshot().Where(record => record.Id.Id == 1701).ShouldHaveSingleItem();
        log.Message.ShouldBe($"Deletion confirmation e-mail accepted by the provider. UserId={_a} Attempts=2 DelayMinutes=7");
        sentCounter.GetMeasurementSnapshot().ShouldHaveSingleItem().Value.ShouldBe(1);
        _throttle.Allowance(Now).ShouldBe(0, "the send was recorded against the budget");
    }

    [Fact]
    [Trait("AC", "FEAT-012/US-1/S1")]
    public async Task Pass_Sent_ButTheLeaseWasLost_DoesNotThrow()
    {
        var row = Row(_a);
        NothingExpired();
        Claims(row);
        SenderReturns(EmailSendResult.Sent());
        CompleteSucceeds(_a, row.LeaseUntil, applied: false);
        SummaryIs();

        await Should.NotThrowAsync(() => Pass().RunPassAsync(Ct));
    }

    // ---- hard stop -----------------------------------------------------------------------------------------------------------

    [Fact]
    [Trait("AC", "FEAT-012/US-1/S7")]
    public async Task Pass_RowsPastTheirHardStop_AreDeletedFirstNeverSent_AndLogged1702WithTheReason()
    {
        var completed = Now.AddHours(-25);
        _store.Setup(s => s.DeleteExpiredAsync(Now, It.IsAny<CancellationToken>())).Callback(() => _journal.Add("hard-stop")).ReturnsAsync(
        [
            new ExpiredConfirmation(_a, 5, "ServiceUnavailable", completed),
            new ExpiredConfirmation(_b, 0, null, null),
        ]);
        Claims();
        SummaryIs();
        using var givenUp = _audit.Collect("auth.deletion_confirmation.given_up");

        await Pass().RunPassAsync(Ct);

        _sender.VerifyNoOtherCalls();
        _journal.ShouldBe(["hard-stop", "claim"]);
        var logs = _audit.Logs.GetSnapshot().Where(record => record.Id.Id == 1702).ToList();
        logs.Count.ShouldBe(2);
        logs[0].Level.ShouldBe(LogLevel.Error);
        logs[0].Message.ShouldBe($"Deletion confirmation e-mail given up; the address was deleted without a mail. UserId={_a} Attempts=5 LastFailure=ServiceUnavailable Reason=SendWindowElapsed");
        logs[1].Message.ShouldBe($"Deletion confirmation e-mail given up; the address was deleted without a mail. UserId={_b} Attempts=0 LastFailure=none Reason=ErasureNotCompleted");
        givenUp.GetMeasurementSnapshot().Select(m => m.Tags["reason"]).ShouldBe(["SendWindowElapsed", "ErasureNotCompleted"]);
    }

    [Fact]
    [Trait("AC", "FEAT-012/US-1/S10")]
    public async Task Pass_ARowThatNeverGotMainsConfirmation_IsGivenUpAsErasureNotCompleted_WithoutAnyMail()
    {
        _store.Setup(s => s.DeleteExpiredAsync(It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([new ExpiredConfirmation(_c, 0, null, null)]);
        Claims();
        SummaryIs();

        await Pass().RunPassAsync(Ct);

        _sender.VerifyNoOtherCalls();
        _audit.Logs.GetSnapshot().Single(record => record.Id.Id == 1702).Message.ShouldContain("Reason=ErasureNotCompleted");
    }

    // ---- throttled / transient / permanent -------------------------------------------------------------------------------------

    [Fact]
    [Trait("AC", "FEAT-012/US-1/S6")]
    public async Task Pass_Throttled_PostponesToRetryAfter_CountsNoAttempt_PausesTheBudget_AndGivesTheRestBack()
    {
        _budget.MaxPerMinute = 5;
        _budget.MaxPerHour = 10;
        var first = Row(_a);
        var second = Row(_b);
        NothingExpired();
        Claims(first, second);
        SenderReturns(EmailSendResult.Throttled(TimeSpan.FromSeconds(90)));
        var until = Now + TimeSpan.FromSeconds(90);
        _store.Setup(s => s.PostponeAsync(_a, first.LeaseUntil, until, It.IsAny<CancellationToken>())).ReturnsAsync(true);
        _store.Setup(s => s.PostponeAsync(_b, second.LeaseUntil, until, It.IsAny<CancellationToken>())).ReturnsAsync(true);
        SummaryIs(due: 2, oldest: Now.AddMinutes(-2), earliestDue: until, earliestStop: Now.AddHours(20));
        using var throttled = _audit.Collect("auth.deletion_confirmation.throttled");

        var next = await Pass().RunPassAsync(Ct);

        _sender.Verify(s => s.SendAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()), Times.Once);
        _store.Verify(s => s.RecordFailureAsync(It.IsAny<Guid>(), It.IsAny<DateTimeOffset>(), It.IsAny<DateTimeOffset>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        _throttle.Allowance(Now).ShouldBe(0);
        _throttle.NextAvailableAt(Now).ShouldBe(until);
        next.ShouldBe(until, "the next pass is when the provider allows sending again");
        throttled.GetMeasurementSnapshot().ShouldHaveSingleItem();
        var log = _audit.Logs.GetSnapshot().Single(record => record.Id.Id == 3703);
        log.Level.ShouldBe(LogLevel.Information);
        log.Message.ShouldBe($"The mail provider asked to slow down; deletion confirmations wait. UserId={_a} RetryAfterSeconds=90");
    }

    [Theory]
    [Trait("AC", "FEAT-012/US-1/S6")]
    [InlineData(0, 1)]
    [InlineData(1, 5)]
    [InlineData(2, 15)]
    [InlineData(3, 60)]
    [InlineData(9, 240)]
    public async Task Pass_Transient_CountsTheAttemptAndFollowsTheBackoffTable_StoringTheCodeOnly(int previousAttempts, int minutes)
    {
        var row = Row(_a, attempts: previousAttempts);
        NothingExpired();
        Claims(row);
        SenderReturns(EmailSendResult.TransientFailure("ServiceUnavailable"));
        _store.Setup(s => s.RecordFailureAsync(_a, row.LeaseUntil, Now.AddMinutes(minutes), "ServiceUnavailable", It.IsAny<CancellationToken>())).ReturnsAsync(true);
        SummaryIs(due: 1, oldest: Now.AddMinutes(-2), earliestDue: Now.AddMinutes(minutes), earliestStop: row.DeleteBy);

        var next = await Pass().RunPassAsync(Ct);

        _store.Verify(s => s.RecordFailureAsync(_a, row.LeaseUntil, Now.AddMinutes(minutes), "ServiceUnavailable", It.IsAny<CancellationToken>()), Times.Once);
        _store.Verify(s => s.CompleteAsync(It.IsAny<Guid>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Never);
        var log = _audit.Logs.GetSnapshot().Single(record => record.Id.Id == 3702);
        log.Level.ShouldBe(LogLevel.Warning);
        log.Message.ShouldBe($"A deletion confirmation e-mail failed temporarily. UserId={_a} Attempt={previousAttempts + 1} Code=ServiceUnavailable NextAttemptInSeconds={minutes * 60}");
        next.ShouldNotBeNull();
        next.Value.ShouldBeGreaterThanOrEqualTo(Now.AddMinutes(minutes));
    }

    [Fact]
    [Trait("AC", "FEAT-012/US-1/S7")]
    public async Task Pass_Transient_NeverSchedulesTheNextAttemptPastTheHardStop()
    {
        var row = Row(_a, attempts: 5, deleteIn: TimeSpan.FromMinutes(30));
        NothingExpired();
        Claims(row);
        SenderReturns(EmailSendResult.TransientFailure("Timeout"));
        _store.Setup(s => s.RecordFailureAsync(_a, row.LeaseUntil, row.DeleteBy, "Timeout", It.IsAny<CancellationToken>())).ReturnsAsync(true);
        SummaryIs(due: 1, oldest: Now.AddHours(-1), earliestDue: row.DeleteBy, earliestStop: row.DeleteBy);

        await Pass().RunPassAsync(Ct);

        _store.Verify(s => s.RecordFailureAsync(_a, row.LeaseUntil, row.DeleteBy, "Timeout", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-012/US-1/S8")]
    public async Task Pass_Permanent_DeletesTheRowAtOnce_Logs1703WithTheCode_AndNeverRetries()
    {
        var row = Row(_a, attempts: 2);
        NothingExpired();
        Claims(row);
        SenderReturns(EmailSendResult.PermanentFailure("InvalidRecipientEmailAddress"));
        CompleteSucceeds(_a, row.LeaseUntil);
        SummaryIs();
        using var rejected = _audit.Collect("auth.deletion_confirmation.rejected");

        await Pass().RunPassAsync(Ct);

        _journal.ShouldBe(["hard-stop", "claim", "send", "complete"]);
        _store.Verify(s => s.RecordFailureAsync(It.IsAny<Guid>(), It.IsAny<DateTimeOffset>(), It.IsAny<DateTimeOffset>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        var log = _audit.Logs.GetSnapshot().Single(record => record.Id.Id == 1703);
        log.Message.ShouldBe($"Deletion confirmation e-mail rejected by the provider for good; the address was deleted. UserId={_a} Attempts=3 Code=InvalidRecipientEmailAddress");
        rejected.GetMeasurementSnapshot().ShouldHaveSingleItem();
    }

    [Fact]
    [Trait("AC", "FEAT-012/US-1/S8")]
    public async Task Pass_AnAddressNoMessageCanCarry_IsRejectedWithoutAskingTheProvider()
    {
        var row = Row(_a, address: "not an address\r\nBcc: x@example.test");
        NothingExpired();
        Claims(row);
        CompleteSucceeds(_a, row.LeaseUntil);
        SummaryIs();

        await Pass().RunPassAsync(Ct);

        _sender.VerifyNoOtherCalls();
        _audit.Logs.GetSnapshot().Single(record => record.Id.Id == 1703).Message.ShouldContain("Code=InvalidAddress");
    }

    [Fact]
    [Trait("AC", "FEAT-012/US-1/S6")]
    public async Task Pass_TheSenderThrows_CountsAsATransientFailure_AndNothingOfTheExceptionIsKept()
    {
        var row = Row(_a);
        NothingExpired();
        Claims(row);
        _sender.Setup(s => s.SendAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException($"could not deliver to {Address}"));
        _store.Setup(s => s.RecordFailureAsync(_a, row.LeaseUntil, Now.AddMinutes(1), "SenderException", It.IsAny<CancellationToken>())).ReturnsAsync(true);
        SummaryIs(due: 1, oldest: Now.AddMinutes(-2), earliestDue: Now.AddMinutes(1), earliestStop: row.DeleteBy);

        await Pass().RunPassAsync(Ct);

        _store.Verify(s => s.RecordFailureAsync(_a, row.LeaseUntil, Now.AddMinutes(1), "SenderException", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Pass_TheHostIsStopping_TheCancellationPropagates()
    {
        using var cts = new CancellationTokenSource();
        var row = Row(_a);
        NothingExpired();
        Claims(row);
        _sender.Setup(s => s.SendAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                cts.Cancel();
                throw new OperationCanceledException(cts.Token);
            });

        await Should.ThrowAsync<OperationCanceledException>(() => Pass().RunPassAsync(cts.Token));
    }

    // ---- budget, leases, cap -------------------------------------------------------------------------------------------------------

    [Fact]
    [Trait("AC", "FEAT-012/US-1/S6")]
    public async Task Pass_RespectsTheAuthBudgetOfOnePerMinute_ClaimsOneAndQueuesTheRest()
    {
        var row = Row(_a);
        NothingExpired();
        _store.Setup(s => s.ClaimDueAsync(It.IsAny<DateTimeOffset>(), _options.LeaseDuration, 1, It.IsAny<CancellationToken>())).ReturnsAsync([row]);
        SenderReturns(EmailSendResult.Sent());
        CompleteSucceeds(_a, row.LeaseUntil);
        SummaryIs(due: 2, oldest: Now.AddMinutes(-2), earliestDue: Now, earliestStop: Now.AddHours(20));

        var next = await Pass().RunPassAsync(Ct);

        _store.Verify(s => s.ClaimDueAsync(It.IsAny<DateTimeOffset>(), It.IsAny<TimeSpan>(), 1, It.IsAny<CancellationToken>()), Times.Once);
        next.ShouldBe(Now + TimeSpan.FromMinutes(1), "the second row waits for the next free slot of the budget");
    }

    [Fact]
    [Trait("AC", "FEAT-012/US-1/S6")]
    public async Task Pass_WhenTheHourlyBudgetIsSpent_ClaimsNothing_AndWakesWhenTheOldestSendLeavesTheHour()
    {
        _throttle.Record(Now.AddMinutes(-30));
        _throttle.Record(Now.AddMinutes(-5));
        NothingExpired();
        SummaryIs(due: 1, oldest: Now.AddMinutes(-2), earliestDue: Now, earliestStop: Now.AddHours(20));

        var next = await Pass().RunPassAsync(Ct);

        _store.Verify(s => s.ClaimDueAsync(It.IsAny<DateTimeOffset>(), It.IsAny<TimeSpan>(), It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Never);
        _sender.VerifyNoOtherCalls();
        next.ShouldBe(Now.AddMinutes(30), "two sends per hour: the next slot opens when the first send is an hour old");
    }

    [Fact]
    [Trait("AC", "FEAT-012/US-1/S6")]
    public async Task Pass_AnotherDispatcherHoldsTheRow_NothingIsClaimedAndNothingIsSent()
    {
        NothingExpired();
        Claims();
        SummaryIs(due: 1, oldest: Now.AddMinutes(-2), earliestDue: Now.AddMinutes(14), earliestStop: Now.AddHours(20));

        var next = await Pass().RunPassAsync(Ct);

        _sender.VerifyNoOtherCalls();
        next.ShouldBe(Now.AddMinutes(14), "the pass wakes when the other lease runs out");
    }

    [Fact]
    [Trait("AC", "FEAT-012/US-1/S6")]
    public async Task Pass_IsCutOffAtTheCap_AndLeavesTheRestToTheirLeases()
    {
        _budget.MaxPerMinute = 5;
        _budget.MaxPerHour = 10;
        var first = Row(_a);
        var second = Row(_b);
        NothingExpired();
        Claims(first, second);
        _sender.Setup(s => s.SendAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                _time.Advance(DeletionConfirmationOptions.MaxPassDuration + TimeSpan.FromSeconds(1));
                return Task.FromResult(EmailSendResult.Sent());
            });
        _store.Setup(s => s.CompleteAsync(_a, first.LeaseUntil, It.IsAny<CancellationToken>())).ReturnsAsync(true);
        SummaryIs(due: 1, oldest: Now.AddMinutes(-12), earliestDue: Now.AddMinutes(5), earliestStop: Now.AddHours(20));

        await Pass().RunPassAsync(Ct);

        _sender.Verify(s => s.SendAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()), Times.Once);
        _store.Verify(s => s.CompleteAsync(_b, It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Never);
        DeletionConfirmationOptions.MaxPassDuration.ShouldBeLessThan(_options.LeaseDuration);
    }

    // ---- summary, gauges, wake-up -------------------------------------------------------------------------------------------------------

    [Fact]
    [Trait("AC", "FEAT-012/US-2/S1")]
    public async Task Pass_RefreshesTheGauges_AndLogsTheSummaryAtInformationWhileTheOldestWaitIsShort()
    {
        NothingExpired();
        Claims();
        SummaryIs(due: 2, waiting: 3, oldest: Now.AddMinutes(-20), earliestDue: Now.AddMinutes(1), earliestStop: Now.AddDays(29));
        using var pending = new MetricCollector<int>(_audit.MeterFactory, AuthMetrics.MeterName, "auth.deletion_confirmation.pending");
        using var age = new MetricCollector<long>(_audit.MeterFactory, AuthMetrics.MeterName, "auth.deletion_confirmation.oldest_due_age_seconds");

        await Pass().RunPassAsync(Ct);
        pending.RecordObservableInstruments();
        age.RecordObservableInstruments();

        pending.GetMeasurementSnapshot().ToDictionary(m => (string)m.Tags["state"]!, m => m.Value)
            .ShouldBe(new Dictionary<string, int> { ["due"] = 2, ["waiting_for_erasure"] = 3 });
        age.LastMeasurement!.Value.ShouldBe(1200);
        var log = _audit.Logs.GetSnapshot().Single(record => record.Id.Id == 3704);
        log.Level.ShouldBe(LogLevel.Information);
        log.Message.ShouldBe("Deletion confirmations: 2 due, 3 waiting for the erasure; the oldest due one has waited 20 minutes.");
    }

    [Fact]
    [Trait("AC", "FEAT-012/US-2/S1")]
    public async Task Pass_ADueConfirmationOlderThanOneHour_MakesTheSummaryAWarning()
    {
        NothingExpired();
        Claims();
        SummaryIs(due: 1, oldest: Now.AddMinutes(-61), earliestDue: Now.AddMinutes(1), earliestStop: Now.AddHours(1));

        await Pass().RunPassAsync(Ct);

        _audit.Logs.GetSnapshot().Single(record => record.Id.Id == 3704).Level.ShouldBe(LogLevel.Warning);
    }

    [Fact]
    [Trait("AC", "FEAT-012/US-1/S10")]
    public async Task Pass_OnlyRowsWaitingForTheErasure_WakesAtTheNextHardStopAndNotBefore()
    {
        var stop = Now.AddDays(29);
        NothingExpired();
        Claims();
        SummaryIs(waiting: 2, earliestStop: stop);

        var next = await Pass().RunPassAsync(Ct);

        next.ShouldBe(stop);
    }

    [Fact]
    [Trait("AC", "FEAT-012/US-1/S6")]
    public async Task Pass_NoRowsAtAll_ReturnsNull_SoTheDispatcherSleepsWithoutATimer()
    {
        NothingExpired();
        Claims();
        SummaryIs();

        (await Pass().RunPassAsync(Ct)).ShouldBeNull();
        _audit.Logs.GetSnapshot().ShouldNotContain(record => record.Id.Id == 3704, "nothing stored, nothing to report");
    }

    [Fact]
    [Trait("AC", "FEAT-012/US-1/S6")]
    public async Task Pass_ADueRowAndAnEarlierHardStop_WakesAtTheStop()
    {
        var stop = Now.AddMinutes(10);
        NothingExpired();
        Claims();
        SummaryIs(due: 1, oldest: Now.AddMinutes(-2), earliestDue: Now.AddHours(1), earliestStop: stop);

        (await Pass().RunPassAsync(Ct)).ShouldBe(stop);
    }

    // ---- privacy -------------------------------------------------------------------------------------------------------------------

    [Fact]
    [Trait("AC", "FEAT-012/US-1/S11")]
    public async Task Pass_NoOutcome_PutsTheAddressIntoAnyLogStateScopeMetricTagOrException()
    {
        _budget.MaxPerMinute = 100;
        _budget.MaxPerHour = 100;
        var rows = new[]
        {
            Row(_a),
            Row(_b, attempts: 1),
            Row(_c, attempts: 2),
            Row(Guid.Parse("dddddddd-0000-0000-0000-000000000004")),
            Row(Guid.Parse("eeeeeeee-0000-0000-0000-000000000005")),
        };
        NothingExpired();
        Claims(rows);
        var results = new Queue<Func<EmailSendResult>>(
        [
            EmailSendResult.Sent,
            () => EmailSendResult.TransientFailure("Timeout"),
            () => EmailSendResult.PermanentFailure("InvalidRecipient"),
            () => throw new InvalidOperationException($"failed for {Address}"),
            () => EmailSendResult.Throttled(TimeSpan.FromSeconds(30)),
        ]);
        _sender.Setup(s => s.SendAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .Returns(() => Task.FromResult(results.Dequeue()()));
        _store.Setup(s => s.CompleteAsync(It.IsAny<Guid>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);
        _store.Setup(s => s.RecordFailureAsync(It.IsAny<Guid>(), It.IsAny<DateTimeOffset>(), It.IsAny<DateTimeOffset>(), It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);
        _store.Setup(s => s.PostponeAsync(It.IsAny<Guid>(), It.IsAny<DateTimeOffset>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);
        SummaryIs(due: 3, waiting: 1, oldest: Now.AddMinutes(-90), earliestDue: Now.AddMinutes(1), earliestStop: Now.AddHours(1));
        var collectors = _counterNames
            .Select(name => _audit.Collect($"auth.deletion_confirmation.{name}"))
            .ToList();

        await Pass().RunPassAsync(Ct);

        var records = _audit.Logs.GetSnapshot();
        records.ShouldNotBeEmpty();
        foreach (var record in records)
        {
            record.Message.ShouldNotContain(Address);
            record.Message.ShouldNotContain("secret.person");
            record.Message.ShouldNotContain("@");
            record.Exception.ShouldBeNull();
            foreach (var pair in record.StructuredState ?? [])
            {
                pair.Key.ShouldNotContain("Email", Case.Insensitive);
                (pair.Value ?? string.Empty).ShouldNotContain("secret.person");
            }

            record.Scopes.ShouldBeEmpty();
        }

        var measurements = collectors.SelectMany(collector => collector.GetMeasurementSnapshot()).ToList();
        measurements.Count.ShouldBeGreaterThanOrEqualTo(3, "sent, rejected and throttled were counted");
        var tags = measurements.SelectMany(measurement => measurement.Tags).ToList();
        tags.ShouldAllBe(tag => tag.Key == "reason" || tag.Key == "state");
        tags.ShouldNotContain(tag => (tag.Value == null ? string.Empty : tag.Value.ToString()!).Contains("secret", StringComparison.OrdinalIgnoreCase));
        collectors.ForEach(collector => collector.Dispose());
        _audit.Logs.GetSnapshot().Select(record => record.Id.Id).ShouldBeSubsetOf([1701, 1703, 3702, 3703, 3704]);
    }

    [Fact]
    [Trait("AC", "FEAT-012/US-1/S11")]
    public async Task Pass_AProviderCodeWithAnAddressInIt_ReachesTheLogAndTheStoreOnlyCleaned()
    {
        var row = Row(_a);
        NothingExpired();
        Claims(row);
        SenderReturns(EmailSendResult.TransientFailure($"Rejected {Address}"));
        _store.Setup(s => s.RecordFailureAsync(_a, row.LeaseUntil, Now.AddMinutes(1), "Rejected_secret.person_example.test", It.IsAny<CancellationToken>())).ReturnsAsync(true);
        SummaryIs(due: 1, oldest: Now.AddMinutes(-2), earliestDue: Now.AddMinutes(1), earliestStop: row.DeleteBy);

        await Pass().RunPassAsync(Ct);

        var log = _audit.Logs.GetSnapshot().Single(record => record.Id.Id == 3702);
        log.Message.ShouldNotContain("@");
        log.Message.ShouldContain("Code=Rejected_secret.person_example.test");
    }

    [Fact]
    [Trait("AC", "FEAT-012/US-1/S11")]
    public void DueConfirmation_ToString_PrintsNoAddress()
    {
        Row(_a).ToString().ShouldNotContain("secret");
        Row(_a).ToString().ShouldNotContain("@");
    }
}
