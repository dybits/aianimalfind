using AIAnimalFind.Email;
using Main.Application.Email;
using Main.Application.Observability;
using Main.Domain.Email;
using Main.UnitTests.TestSupport;
using Microsoft.Extensions.Diagnostics.Metrics.Testing;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace Main.UnitTests.Application.Email;

/// <summary>
/// One pass of the e-mail dispatcher (FEAT-011 T8) with strict collaborators and fake time: success deletes, the budget of 5 per
/// minute and 10 per hour, 429, the backoff table, permanent failures, erased recipients, the lease argument and log privacy.
/// </summary>
public sealed class EmailDispatchServiceTests : IDisposable
{
    private const string RecipientAddress = "author.private@example.org";
    private const string CounterpartAddress = "requester.private@example.org";

    private static readonly Guid _recipient = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001");
    private static readonly Guid _counterpart = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000002");
    private static readonly Guid _request = Guid.Parse("bbbbbbbb-0000-0000-0000-000000000001");
    private static readonly DateTimeOffset _now = new(2026, 10, 28, 10, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset _lease = _now.AddMinutes(15);

    private readonly Mock<IEmailOutboxStore> _store = new(MockBehavior.Strict);
    private readonly Mock<IEmailAddressLookup> _addresses = new(MockBehavior.Strict);
    private readonly Mock<IEmailContextLookup> _contexts = new(MockBehavior.Strict);
    private readonly Mock<IEmailSender> _sender = new(MockBehavior.Strict);
    private readonly FakeTimeProvider _time = new(_now);
    private readonly TestMeterFactory _meters = new();
    private readonly FakeLogger<EmailDispatchService> _logger = new();
    private readonly EmailOptions _options = new();
    private readonly EmailSendThrottle _throttle;
    private readonly List<EmailMessage> _sent = [];

    public EmailDispatchServiceTests()
    {
        _throttle = new EmailSendThrottle(Options.Create(new EmailSendBudgetOptions { MaxPerMinute = 5, MaxPerHour = 10 }));
        _addresses.Setup(a => a.FindAddressAsync(_recipient, It.IsAny<CancellationToken>())).ReturnsAsync(RecipientAddress);
        _addresses.Setup(a => a.FindAddressAsync(_counterpart, It.IsAny<CancellationToken>())).ReturnsAsync(CounterpartAddress);
        _addresses.Setup(a => a.AreAllLiveAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);
        _contexts.Setup(c => c.FindAsync(_request, It.IsAny<EmailKind>(), It.IsAny<CancellationToken>())).ReturnsAsync(new EmailContext("Lost grey cat", _now.AddDays(7)));
        Summary(0, null, null);
    }

    public void Dispose() => _meters.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private EmailDispatchService Service() => new(
        _store.Object,
        _addresses.Object,
        _contexts.Object,
        new Mock<IMatchMailContextLookup>(MockBehavior.Strict).Object,
        new EmailTemplateRenderer(Options.Create(new EmailSenderOptions { WebBaseUrl = "https://web.example" })),
        _sender.Object,
        _throttle,
        Options.Create(_options),
        _time,
        new MainMetrics(_meters),
        _logger);

    private static DueEmail Row(long id, EmailKind kind = EmailKind.ContactRequested, int attempts = 0) =>
        new(
            id,
            Guid.Parse($"55555555-0000-0000-0000-{id:D12}"),
            kind,
            _recipient,
            kind == EmailKind.ContactAccepted ? _counterpart : null,
            kind == EmailKind.ContactNotAcceptedNeutral ? null : _request,
            attempts,
            _now.AddMinutes(-10 * id),
            _lease);

    private void Claims(params DueEmail[] rows) =>
        _store.Setup(s => s.ClaimDueAsync(It.IsAny<DateTimeOffset>(), It.IsAny<TimeSpan>(), It.IsAny<int>(), It.IsAny<CancellationToken>())).ReturnsAsync(rows);

    private void Summary(int pending, DateTimeOffset? oldest, DateTimeOffset? earliestWake) =>
        _store.Setup(s => s.GetSummaryAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new EmailOutboxSummary(pending, oldest, earliestWake));

    private void SenderReturns(EmailSendResult result) =>
        _sender.Setup(s => s.SendAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .Callback<EmailMessage, CancellationToken>((message, _) => _sent.Add(message))
            .ReturnsAsync(result);

    private void Completes() => _store.Setup(s => s.CompleteAsync(It.IsAny<long>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);

    [Fact]
    [Trait("AC", "FEAT-011/NFR-Reliability")]
    public async Task Pass_Success_SendsTheRenderedMail_DeletesTheRow_AndCountsIt()
    {
        Claims(Row(1));
        SenderReturns(EmailSendResult.Sent());
        Completes();
        using var sent = new MetricCollector<long>(_meters, "AIAnimalFind.Main", "main.emails.sent");

        var next = await Service().RunPassAsync(Ct);

        next.ShouldBeNull();
        _sent.ShouldHaveSingleItem().To.ShouldBe(RecipientAddress);
        _sent[0].Subject.ShouldBe(EmailTemplateRenderer.RequestedSubject);
        _store.Verify(s => s.CompleteAsync(1, _lease, It.IsAny<CancellationToken>()), Times.Once);
        sent.GetMeasurementSnapshot().Single().Tags["kind"].ShouldBe("ContactRequested");
        var log = _logger.Collector.GetSnapshot().ShouldHaveSingleItem();
        log.Id.Id.ShouldBe(8801);
    }

    [Fact]
    [Trait("AC", "FEAT-011/NFR-Reliability")]
    public async Task Pass_ClaimsWithTheConfiguredLease_AtTheCurrentTime()
    {
        _options.LeaseDuration = TimeSpan.FromMinutes(7);
        Claims();

        await Service().RunPassAsync(Ct);

        _store.Verify(s => s.ClaimDueAsync(_now, TimeSpan.FromMinutes(7), 5, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-011/NFR-Reliability")]
    public async Task Pass_SendsInTheOrderOfTheClaim_AcceptedBeforeRequested()
    {
        Claims(Row(2, EmailKind.ContactAccepted), Row(1, EmailKind.ContactRequested));
        SenderReturns(EmailSendResult.Sent());
        Completes();

        await Service().RunPassAsync(Ct);

        _sent.Select(message => message.Subject).ShouldBe([EmailTemplateRenderer.AcceptedSubject, EmailTemplateRenderer.RequestedSubject]);
        _sent[0].ReplyTo.ShouldBe(CounterpartAddress);
        _sent[0].Text.ShouldContain(CounterpartAddress);
    }

    [Fact]
    [Trait("AC", "FEAT-011/NFR-Reliability")]
    public async Task Pass_NeverClaimsMoreThanTheBudget_FivePerMinute()
    {
        Claims();

        await Service().RunPassAsync(Ct);

        _store.Verify(s => s.ClaimDueAsync(It.IsAny<DateTimeOffset>(), It.IsAny<TimeSpan>(), 5, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-011/NFR-Reliability")]
    public async Task Pass_BudgetUsedUp_SendsNothing_AndWakesWhenTheMinuteSlotFrees()
    {
        Claims(Row(1), Row(2), Row(3), Row(4), Row(5));
        SenderReturns(EmailSendResult.Sent());
        Completes();
        var service = Service();
        Summary(3, _now.AddHours(-1), _now);
        await service.RunPassAsync(Ct);
        _sent.Count.ShouldBe(5);
        _store.Invocations.Clear();
        _sender.Invocations.Clear();
        Summary(3, _now.AddMinutes(-5), _now);

        var next = await service.RunPassAsync(Ct);

        _sender.Verify(s => s.SendAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()), Times.Never);
        _store.Verify(s => s.ClaimDueAsync(It.IsAny<DateTimeOffset>(), It.IsAny<TimeSpan>(), It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Never);
        next.ShouldBe(_now.AddMinutes(1));
    }

    [Fact]
    [Trait("AC", "FEAT-011/NFR-Reliability")]
    public async Task Pass_TenPerHour_TheThirdBatchWaitsUntilTheFirstMailLeavesTheHour()
    {
        var service = Service();
        SenderReturns(EmailSendResult.Sent());
        Completes();

        Claims(Row(1), Row(2), Row(3), Row(4), Row(5));
        Summary(3, _now.AddHours(-1), _now);
        await service.RunPassAsync(Ct);

        _time.Advance(TimeSpan.FromMinutes(1));
        Claims(Row(6), Row(7), Row(8), Row(9), Row(10));
        await service.RunPassAsync(Ct);
        _sent.Count.ShouldBe(10);

        _time.Advance(TimeSpan.FromMinutes(1));
        _store.Invocations.Clear();
        _sender.Invocations.Clear();
        Summary(3, _now.AddHours(-1), _time.GetUtcNow());
        var next = await service.RunPassAsync(Ct);

        _sender.Verify(s => s.SendAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()), Times.Never);
        next.ShouldBe(_now.AddHours(1));
    }

    [Fact]
    [Trait("AC", "FEAT-011/NFR-Reliability")]
    public async Task Pass_SecondBatchAfterAMinute_ClaimsOnlyWhatTheHourStillAllows()
    {
        var service = Service();
        SenderReturns(EmailSendResult.Sent());
        Completes();
        Claims(Row(1), Row(2), Row(3), Row(4), Row(5));
        await service.RunPassAsync(Ct);
        _time.Advance(TimeSpan.FromMinutes(1));
        _store.Invocations.Clear();
        Claims();

        await service.RunPassAsync(Ct);

        _store.Verify(s => s.ClaimDueAsync(It.IsAny<DateTimeOffset>(), It.IsAny<TimeSpan>(), 5, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-011/NFR-Reliability")]
    public async Task Pass_429_HonoursRetryAfter_PostponesTheRestOfTheClaim_AndCountsNoFailure()
    {
        Claims(Row(1), Row(2), Row(3));
        SenderReturns(EmailSendResult.Throttled(TimeSpan.FromSeconds(90)));
        _store.Setup(s => s.PostponeAsync(It.IsAny<long>(), It.IsAny<DateTimeOffset>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);
        using var throttled = new MetricCollector<long>(_meters, "AIAnimalFind.Main", "main.emails.throttled");
        using var failed = new MetricCollector<long>(_meters, "AIAnimalFind.Main", "main.emails.failed");
        Summary(3, _now.AddHours(-1), _now.AddSeconds(90));
        var service = Service();

        var next = await service.RunPassAsync(Ct);

        _sender.Verify(s => s.SendAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()), Times.Once);
        foreach (var id in new long[] { 1, 2, 3 })
        {
            _store.Verify(s => s.PostponeAsync(id, _lease, _now.AddSeconds(90), It.IsAny<CancellationToken>()), Times.Once);
        }

        _store.Verify(s => s.RecordFailureAsync(It.IsAny<long>(), It.IsAny<DateTimeOffset>(), It.IsAny<DateTimeOffset>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        throttled.GetMeasurementSnapshot().Count.ShouldBe(1);
        failed.GetMeasurementSnapshot().ShouldBeEmpty();
        next.ShouldBe(_now.AddSeconds(90));
        _logger.Collector.GetSnapshot().Select(entry => entry.Id.Id).ShouldBe([8804, 8806]);

        // The pause outlives the pass: an immediate second pass sends nothing.
        _sender.Invocations.Clear();
        _store.Invocations.Clear();
        await service.RunPassAsync(Ct);
        _sender.Verify(s => s.SendAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [Trait("AC", "FEAT-011/NFR-Reliability")]
    [InlineData(0, 1)]
    [InlineData(1, 5)]
    [InlineData(2, 30)]
    [InlineData(3, 120)]
    [InlineData(4, 360)]
    [InlineData(5, 720)]
    [InlineData(6, 720)]
    [InlineData(50, 720)]
    public async Task Pass_TransientFailure_IsRetriedAfterTheNextBackoffStep(int previousAttempts, int expectedMinutes)
    {
        Claims(Row(1, attempts: previousAttempts));
        SenderReturns(EmailSendResult.TransientFailure("http-503"));
        _store.Setup(s => s.RecordFailureAsync(1, _lease, _now.AddMinutes(expectedMinutes), "http-503", It.IsAny<CancellationToken>())).ReturnsAsync(true);
        Summary(1, _now.AddHours(-1), _now.AddMinutes(expectedMinutes));
        using var failed = new MetricCollector<long>(_meters, "AIAnimalFind.Main", "main.emails.failed");

        var next = await Service().RunPassAsync(Ct);

        _store.Verify(s => s.RecordFailureAsync(1, _lease, _now.AddMinutes(expectedMinutes), "http-503", It.IsAny<CancellationToken>()), Times.Once);
        _store.Verify(s => s.CompleteAsync(It.IsAny<long>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Never);
        next.ShouldBe(_now.AddMinutes(expectedMinutes));
        var measurement = failed.GetMeasurementSnapshot().Single();
        measurement.Tags["permanent"].ShouldBe(false);
        _logger.Collector.GetSnapshot().Select(entry => entry.Id.Id).ShouldContain(8802);
    }

    [Fact]
    [Trait("AC", "FEAT-011/NFR-Reliability")]
    public async Task Pass_PermanentFailure_KeepsTheRowAsARecord_NeverDeletesIt_AndLogsAnError()
    {
        Claims(Row(1));
        SenderReturns(EmailSendResult.PermanentFailure("InvalidRecipient"));
        _store.Setup(s => s.MarkPermanentlyFailedAsync(1, _lease, _now, "InvalidRecipient", It.IsAny<CancellationToken>())).ReturnsAsync(true);
        using var failed = new MetricCollector<long>(_meters, "AIAnimalFind.Main", "main.emails.failed");

        await Service().RunPassAsync(Ct);

        _store.Verify(s => s.MarkPermanentlyFailedAsync(1, _lease, _now, "InvalidRecipient", It.IsAny<CancellationToken>()), Times.Once);
        _store.Verify(s => s.CompleteAsync(It.IsAny<long>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Never);
        failed.GetMeasurementSnapshot().Single().Tags["permanent"].ShouldBe(true);
        var error = _logger.Collector.GetSnapshot().Single(entry => entry.Level == LogLevel.Error);
        error.Id.Id.ShouldBe(8803);
        error.Message.ShouldContain("InvalidRecipient");
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-4")]
    public async Task Pass_ErasedRecipient_DeletesTheRowWithoutSending()
    {
        _addresses.Setup(a => a.FindAddressAsync(_recipient, It.IsAny<CancellationToken>())).ReturnsAsync((string?)null);
        Claims(Row(1));
        Completes();
        using var dropped = new MetricCollector<long>(_meters, "AIAnimalFind.Main", "main.emails.dropped");
        using var sent = new MetricCollector<long>(_meters, "AIAnimalFind.Main", "main.emails.sent");

        await Service().RunPassAsync(Ct);

        _sender.Verify(s => s.SendAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()), Times.Never);
        _store.Verify(s => s.CompleteAsync(1, _lease, It.IsAny<CancellationToken>()), Times.Once);
        dropped.GetMeasurementSnapshot().Single().Tags["reason"].ShouldBe("author-erased");
        sent.GetMeasurementSnapshot().ShouldBeEmpty();
        _logger.Collector.GetSnapshot().Single().Id.Id.ShouldBe(8805);
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-4")]
    public async Task Pass_ErasedCounterpart_DeletesTheAcceptedMailWithoutSending()
    {
        _addresses.Setup(a => a.FindAddressAsync(_counterpart, It.IsAny<CancellationToken>())).ReturnsAsync((string?)null);
        Claims(Row(1, EmailKind.ContactAccepted));
        Completes();

        await Service().RunPassAsync(Ct);

        _sender.Verify(s => s.SendAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()), Times.Never);
        _store.Verify(s => s.CompleteAsync(1, _lease, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-4")]
    public async Task Pass_AcceptedMail_AsksOnceMoreThatBothPartiesAreLive_RightBeforeSending()
    {
        var order = new List<string>();
        _addresses.Setup(a => a.AreAllLiveAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .Callback(() => order.Add("recheck"))
            .ReturnsAsync(true);
        _sender.Setup(s => s.SendAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .Callback(() => order.Add("send"))
            .ReturnsAsync(EmailSendResult.Sent());
        Claims(Row(1, EmailKind.ContactAccepted));
        Completes();

        await Service().RunPassAsync(Ct);

        order.ShouldBe(["recheck", "send"]);
        _addresses.Verify(a => a.AreAllLiveAsync(It.Is<IReadOnlyCollection<Guid>>(ids => ids.Count == 2 && ids.Contains(_recipient) && ids.Contains(_counterpart)), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-4")]
    public async Task Pass_AcceptedMail_WhenAPartyWasErasedAfterTheAddressesWereRead_IsDroppedNotSent()
    {
        _addresses.Setup(a => a.AreAllLiveAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>())).ReturnsAsync(false);
        Claims(Row(1, EmailKind.ContactAccepted));
        Completes();
        using var dropped = new MetricCollector<long>(_meters, "AIAnimalFind.Main", "main.emails.dropped");

        await Service().RunPassAsync(Ct);

        _sender.Verify(s => s.SendAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()), Times.Never);
        _store.Verify(s => s.CompleteAsync(1, _lease, It.IsAny<CancellationToken>()), Times.Once);
        dropped.GetMeasurementSnapshot().Single().Tags["reason"].ShouldBe("party-erased");
        _logger.Collector.GetSnapshot().Single().Id.Id.ShouldBe(8805);
    }

    [Theory]
    [InlineData(EmailKind.ContactRequested)]
    [InlineData(EmailKind.ContactNotAccepted)]
    [InlineData(EmailKind.ContactNotAcceptedNeutral)]
    [Trait("AC", "FEAT-011/US-4")]
    public async Task Pass_OtherKinds_NeedNoSecondErasureCheck_TheyNameNoOneElsesAddress(EmailKind kind)
    {
        SenderReturns(EmailSendResult.Sent());
        Claims(Row(1, kind));
        Completes();

        await Service().RunPassAsync(Ct);

        _addresses.Verify(a => a.AreAllLiveAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()), Times.Never);
        _sent.ShouldHaveSingleItem();
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-4")]
    public async Task Pass_RequestGoneOrNoLongerFittingTheMail_DeletesTheRowWithoutSending()
    {
        _contexts.Setup(c => c.FindAsync(_request, It.IsAny<EmailKind>(), It.IsAny<CancellationToken>())).ReturnsAsync((EmailContext?)null);
        Claims(Row(1));
        Completes();
        using var dropped = new MetricCollector<long>(_meters, "AIAnimalFind.Main", "main.emails.dropped");

        await Service().RunPassAsync(Ct);

        _sender.Verify(s => s.SendAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()), Times.Never);
        dropped.GetMeasurementSnapshot().Single().Tags["reason"].ShouldBe("request-ended");
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-4")]
    public async Task Pass_NeutralMail_NeedsNoRequestAndNoContext()
    {
        Claims(Row(1, EmailKind.ContactNotAcceptedNeutral));
        SenderReturns(EmailSendResult.Sent());
        Completes();

        await Service().RunPassAsync(Ct);

        _contexts.Verify(c => c.FindAsync(It.IsAny<Guid>(), It.IsAny<EmailKind>(), It.IsAny<CancellationToken>()), Times.Never);
        _sent.ShouldHaveSingleItem().Text.ShouldNotContain("Lost grey cat");
    }

    [Fact]
    public async Task Pass_AcceptedRowWithoutACounterpartId_IsMarkedFailedForGood()
    {
        var broken = Row(1, EmailKind.ContactAccepted) with { CounterpartUserId = null };
        Claims(broken);
        _store.Setup(s => s.MarkPermanentlyFailedAsync(1, _lease, _now, "invalid-row", It.IsAny<CancellationToken>())).ReturnsAsync(true);

        await Service().RunPassAsync(Ct);

        _store.Verify(s => s.MarkPermanentlyFailedAsync(1, _lease, _now, "invalid-row", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Pass_AddressThatIsNotAnAddress_IsMarkedFailedForGood_AndNothingIsSent()
    {
        _addresses.Setup(a => a.FindAddressAsync(_recipient, It.IsAny<CancellationToken>())).ReturnsAsync("not-an-address");
        Claims(Row(1));
        _store.Setup(s => s.MarkPermanentlyFailedAsync(1, _lease, _now, "invalid-message", It.IsAny<CancellationToken>())).ReturnsAsync(true);

        await Service().RunPassAsync(Ct);

        _sender.Verify(s => s.SendAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()), Times.Never);
        _store.Verify(s => s.MarkPermanentlyFailedAsync(1, _lease, _now, "invalid-message", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Pass_UnknownKind_IsMarkedFailedForGood()
    {
        Claims(Row(1, (EmailKind)99));
        _store.Setup(s => s.MarkPermanentlyFailedAsync(1, _lease, _now, "unsupported-kind", It.IsAny<CancellationToken>())).ReturnsAsync(true);

        await Service().RunPassAsync(Ct);

        _store.Verify(s => s.MarkPermanentlyFailedAsync(1, _lease, _now, "unsupported-kind", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Pass_SenderThatThrows_IsATemporaryFailure_NotACrash()
    {
        Claims(Row(1));
        _sender.Setup(s => s.SendAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>())).ThrowsAsync(new InvalidOperationException("boom author.private@example.org"));
        _store.Setup(s => s.RecordFailureAsync(1, _lease, _now.AddMinutes(1), "sender-exception", It.IsAny<CancellationToken>())).ReturnsAsync(true);

        await Service().RunPassAsync(Ct);

        _store.Verify(s => s.RecordFailureAsync(1, _lease, _now.AddMinutes(1), "sender-exception", It.IsAny<CancellationToken>()), Times.Once);
        _logger.Collector.GetSnapshot().ShouldAllBe(entry => !entry.Message.Contains("boom") && !entry.Message.Contains('@'));
    }

    [Fact]
    public async Task Pass_CancellationOfTheHost_Propagates_AndNothingIsRecorded()
    {
        Claims(Row(1));
        using var source = new CancellationTokenSource();
        _sender.Setup(s => s.SendAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .Returns<EmailMessage, CancellationToken>(async (_, token) =>
            {
                await source.CancelAsync();
                token.ThrowIfCancellationRequested();
                return EmailSendResult.Sent();
            });

        await Should.ThrowAsync<OperationCanceledException>(() => Service().RunPassAsync(source.Token));

        _store.Verify(s => s.CompleteAsync(It.IsAny<long>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-011/NFR-Reliability")]
    public async Task Pass_FollowUpCalls_CarryTheLeaseThisDispatcherTook()
    {
        Claims(Row(1));
        SenderReturns(EmailSendResult.Sent());
        Completes();

        await Service().RunPassAsync(Ct);

        _store.Verify(s => s.CompleteAsync(1, _lease, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-011/NFR-Reliability")]
    public async Task Pass_LostLease_IsLoggedNotThrown_AndTheNextRowIsStillHandled()
    {
        Claims(Row(1), Row(2));
        SenderReturns(EmailSendResult.Sent());
        _store.Setup(s => s.CompleteAsync(1, _lease, It.IsAny<CancellationToken>())).ReturnsAsync(false);
        _store.Setup(s => s.CompleteAsync(2, _lease, It.IsAny<CancellationToken>())).ReturnsAsync(true);

        await Should.NotThrowAsync(() => Service().RunPassAsync(Ct));

        _sent.Count.ShouldBe(2);
        var lost = _logger.Collector.GetSnapshot().Single(entry => entry.Id.Id == 8807);
        lost.Level.ShouldBe(LogLevel.Warning);
        lost.Message.ShouldNotContain("@");
    }

    [Fact]
    [Trait("AC", "FEAT-011/NFR-Reliability")]
    public async Task Pass_LostLeaseOnFailureAndPostpone_IsAlsoLoggedNotThrown()
    {
        Claims(Row(1), Row(2));
        SenderReturns(EmailSendResult.Throttled(TimeSpan.FromSeconds(30)));
        _store.Setup(s => s.PostponeAsync(It.IsAny<long>(), _lease, It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).ReturnsAsync(false);

        await Should.NotThrowAsync(() => Service().RunPassAsync(Ct));

        _logger.Collector.GetSnapshot().Count(entry => entry.Id.Id == 8807).ShouldBe(2);
    }

    [Fact]
    [Trait("AC", "FEAT-011/NFR-Reliability")]
    public async Task Pass_NeverRunsLongerThanTheCap_AndTheCapIsShorterThanTheLease()
    {
        EmailOptions.MaxPassDuration.ShouldBeLessThan(_options.LeaseDuration);
        Claims(Row(1), Row(2));
        var started = new SemaphoreSlim(0);
        _sender.Setup(s => s.SendAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .Returns<EmailMessage, CancellationToken>(async (_, token) =>
            {
                started.Release();
                await Task.Delay(Timeout.InfiniteTimeSpan, token);
                return EmailSendResult.Sent();
            });
        var pass = Service().RunPassAsync(Ct);
        (await started.WaitAsync(TimeSpan.FromSeconds(5), Ct)).ShouldBeTrue();

        _time.Advance(EmailOptions.MaxPassDuration);
        await pass.WaitAsync(TimeSpan.FromSeconds(5), Ct);

        _sender.Verify(s => s.SendAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()), Times.Once);
        _store.Verify(s => s.CompleteAsync(It.IsAny<long>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Never);
        _logger.Collector.GetSnapshot().ShouldContain(entry => entry.Id.Id == 8808);
    }

    [Fact]
    [Trait("AC", "FEAT-011/NFR-Reliability")]
    public async Task Pass_NothingPending_ReturnsNull_AndZeroesTheGauges()
    {
        Claims();
        Summary(0, null, null);
        using var pending = new MetricCollector<int>(_meters, "AIAnimalFind.Main", "main.emails.pending");

        var next = await Service().RunPassAsync(Ct);

        next.ShouldBeNull();
        pending.RecordObservableInstruments();
        pending.LastMeasurement!.Value.ShouldBe(0);
        _logger.Collector.GetSnapshot().ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-011/NFR-Reliability")]
    public async Task Pass_Pending_SetsTheGauges_AndReturnsTheEarliestWake()
    {
        Claims();
        Summary(3, _now.AddMinutes(-30), _now.AddMinutes(4));
        using var pending = new MetricCollector<int>(_meters, "AIAnimalFind.Main", "main.emails.pending");
        using var age = new MetricCollector<long>(_meters, "AIAnimalFind.Main", "main.emails.oldest_age");

        var next = await Service().RunPassAsync(Ct);

        next.ShouldBe(_now.AddMinutes(4));
        pending.RecordObservableInstruments();
        pending.LastMeasurement!.Value.ShouldBe(3);
        age.RecordObservableInstruments();
        age.LastMeasurement!.Value.ShouldBe(30 * 60);
        var log = _logger.Collector.GetSnapshot().ShouldHaveSingleItem();
        log.Id.Id.ShouldBe(8806);
        log.Level.ShouldBe(LogLevel.Information);
        log.Message.ShouldBe("3 e-mails are waiting in the outbox; the oldest was queued 30 minutes ago.");
    }

    [Fact]
    [Trait("AC", "FEAT-011/NFR-Reliability")]
    public async Task Pass_MailPendingForMoreThanAnHour_LogsAWarning()
    {
        Claims();
        Summary(1, _now.AddMinutes(-61), _now);

        await Service().RunPassAsync(Ct);

        _logger.Collector.GetSnapshot().ShouldHaveSingleItem().Level.ShouldBe(LogLevel.Warning);
    }

    [Fact]
    [Trait("AC", "FEAT-011/NFR-Reliability")]
    public async Task Pass_BackloggedButBudgetUsed_NextWakeIsTheLaterOfDueAndBudget()
    {
        var service = Service();
        SenderReturns(EmailSendResult.Sent());
        Completes();
        Claims(Row(1), Row(2), Row(3), Row(4), Row(5));
        Summary(4, _now.AddMinutes(-1), _now);

        var next = await service.RunPassAsync(Ct);

        // Rows are due now, but the minute budget is used up: the next pass is when the first send leaves the minute.
        next.ShouldBe(_now.AddMinutes(1));
    }

    [Fact]
    [Trait("AC", "FEAT-011/BR-13")]
    public async Task Pass_LogsAndMetricTags_NeverContainAnAddressTitleOrBody()
    {
        Claims(Row(1), Row(2, EmailKind.ContactAccepted), Row(3), Row(4, EmailKind.ContactNotAccepted));
        var results = new Queue<EmailSendResult>(
        [
            EmailSendResult.Sent(),
            EmailSendResult.TransientFailure("http-503"),
            EmailSendResult.PermanentFailure("InvalidRecipient"),
            EmailSendResult.Sent(),
        ]);
        _sender.Setup(s => s.SendAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>())).ReturnsAsync(() => results.Dequeue());
        Completes();
        _store.Setup(s => s.RecordFailureAsync(It.IsAny<long>(), It.IsAny<DateTimeOffset>(), It.IsAny<DateTimeOffset>(), It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);
        _store.Setup(s => s.MarkPermanentlyFailedAsync(It.IsAny<long>(), It.IsAny<DateTimeOffset>(), It.IsAny<DateTimeOffset>(), It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);
        Summary(2, _now.AddMinutes(-5), _now.AddMinutes(1));
        using var all = new MetricCollector<long>(_meters, "AIAnimalFind.Main", "main.emails.sent");

        await Service().RunPassAsync(Ct);

        var logs = _logger.Collector.GetSnapshot();
        logs.Count.ShouldBeGreaterThan(3);
        logs.ShouldAllBe(entry => !entry.Message.Contains('@') && !entry.Message.Contains("example.org") && !entry.Message.Contains("grey cat", StringComparison.OrdinalIgnoreCase));
        foreach (var measurement in all.GetMeasurementSnapshot())
        {
            measurement.Tags.Values.ShouldAllBe(value => value == null || !value.ToString()!.Contains('@'));
        }
    }

    [Theory]
    [InlineData(EmailKind.ContactRequested)]
    [InlineData(EmailKind.ContactAccepted)]
    [InlineData(EmailKind.ContactNotAccepted)]
    [Trait("AC", "FEAT-011/NFR-privacy")]
    public async Task Pass_AsksTheContextLookupWithTheKindOfTheRow_AndDropsWhatNoLongerFits(EmailKind kind)
    {
        _contexts.Setup(c => c.FindAsync(_request, kind, It.IsAny<CancellationToken>())).ReturnsAsync((EmailContext?)null);
        Claims(Row(1, kind));
        Completes();
        using var dropped = new MetricCollector<long>(_meters, "AIAnimalFind.Main", "main.emails.dropped");

        await Service().RunPassAsync(Ct);

        _contexts.Verify(c => c.FindAsync(_request, kind, It.IsAny<CancellationToken>()), Times.Once);
        _sender.Verify(s => s.SendAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()), Times.Never);
        dropped.GetMeasurementSnapshot().Single().Tags["reason"].ShouldBe("request-ended");
    }
}
