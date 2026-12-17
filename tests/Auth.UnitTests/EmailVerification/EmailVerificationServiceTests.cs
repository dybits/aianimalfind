using AIAnimalFind.Email;
using Auth.Infrastructure.DeletionConfirmations;
using Auth.Infrastructure.EmailVerification;
using Auth.Infrastructure.Persistence;
using Auth.UnitTests.TestSupport;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace Auth.UnitTests.EmailVerification;

/// <summary>Issue and resend rules of e-mail verification (FEAT-013 T5, ADR-0025): cooldown, hourly cap, budget, send outcomes, no personal data in logs.</summary>
public sealed class EmailVerificationServiceTests : IDisposable
{
    private const string Address = "secret.person@example.test";
    private const string Token = "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA";

    private static readonly Guid _user = Guid.Parse("11111111-2222-3333-4444-555555555555");
    private static readonly Guid _rowId = Guid.Parse("99999999-8888-7777-6666-555555555555");

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 11, 1, 12, 0, 0, TimeSpan.Zero));
    private readonly Mock<IEmailVerificationStore> _store = new(MockBehavior.Strict);
    private readonly Mock<ITransactionRunner> _transactions = new(MockBehavior.Strict);
    private readonly Mock<IEmailVerificationTokenGenerator> _tokens = new(MockBehavior.Strict);
    private readonly Mock<IEmailSender> _sender = new(MockBehavior.Strict);
    private readonly DeletionConfirmationBacklog _backlog = new();
    private readonly FakeSendBudget _sendBudget = new();
    private readonly FakeEmailSendLog _sendLog = new();
    private readonly EmailVerificationOptions _options = new();
    private readonly EmailSenderOptions _emailOptions = new() { WebBaseUrl = "https://app.example.test" };
    private readonly EmailSendThrottle _throttle = new(Options.Create(new EmailSendBudgetOptions { MaxPerMinute = 5, MaxPerHour = 2 }));
    private readonly AuditHarness _audit = new();
    private readonly TestIdentity _identity = TestIdentity.Create();
    private readonly List<(byte[] Hash, DateTimeOffset Now, DateTimeOffset ExpiresAt, DateTimeOffset TrimBefore)> _issued = [];
    private int _committed;
    private int _rolledBack;

    public EmailVerificationServiceTests()
    {
        _transactions.Setup(t => t.RunAsync(It.IsAny<Func<CancellationToken, Task<bool>>>(), It.IsAny<CancellationToken>()))
            .Returns(async (Func<CancellationToken, Task<bool>> operation, CancellationToken ct) =>
            {
                if (await operation(ct))
                {
                    _committed++;
                }
                else
                {
                    _rolledBack++;
                }
            });
        _tokens.Setup(t => t.Generate()).Returns(Token);
    }

    public void Dispose()
    {
        _audit.Dispose();
        _identity.Dispose();
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private DateTimeOffset Now => _time.GetUtcNow();

    private EmailVerificationService Service() => new(
        _store.Object,
        _transactions.Object,
        _tokens.Object,
        _sender.Object,
        _throttle,
        new FakeSendBudget(),
        new FakeEmailSendLog(),
        _backlog,
        Options.Create(_options),
        Options.Create(_emailOptions),
        _identity.UserManager,
        TestRemoval.Off(),
        _time,
        _audit.Audit,
        _audit.LoggerFactory.CreateLogger<EmailVerificationService>());

    private void Account(bool confirmed = false, string? email = Address) =>
        _store.Setup(s => s.LockAccountAsync(_user, It.IsAny<CancellationToken>())).ReturnsAsync(new VerificationAccount(email, confirmed));

    private void History(DateTimeOffset? last, int inWindow = 0, DateTimeOffset? oldest = null) =>
        _store.Setup(s => s.GetHistoryAsync(_user, It.IsAny<DateTimeOffset>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new VerificationHistory(last, inWindow, oldest));

    private void IssueWorks() =>
        _store.Setup(s => s.IssueAsync(_user, It.IsAny<byte[]>(), It.IsAny<DateTimeOffset>(), It.IsAny<DateTimeOffset>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .Callback((Guid _, byte[] hash, DateTimeOffset now, DateTimeOffset expires, DateTimeOffset trim, CancellationToken _) => _issued.Add((hash, now, expires, trim)))
            .ReturnsAsync(_rowId);

    private List<EmailMessage> SenderReturns(EmailSendResult result)
    {
        var sent = new List<EmailMessage>();
        _sender.Setup(s => s.SendAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .Callback((EmailMessage message, CancellationToken _) => sent.Add(message))
            .ReturnsAsync(result);
        return sent;
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-1/S1")]
    public async Task Registration_IssuesALink_SkipsCooldownAndHourlyChecks_AndSendsTheMail()
    {
        Account();
        IssueWorks();
        var sent = SenderReturns(EmailSendResult.Sent());

        var result = await Service().IssueAsync(_user, EmailVerificationOrigin.Registration, Ct);

        result.ShouldBe(new EmailVerificationIssueResult(EmailVerificationIssueStatus.Sent));
        _store.Verify(s => s.GetHistoryAsync(It.IsAny<Guid>(), It.IsAny<DateTimeOffset>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Never);
        var message = sent.ShouldHaveSingleItem();
        message.MessageId.ShouldBe(_rowId);
        message.To.ShouldBe(Address);
        message.Text.ShouldContain("https://app.example.test/verify-email?token=" + Token);
        _committed.ShouldBe(1);
        var issue = _issued.ShouldHaveSingleItem();
        issue.ExpiresAt.ShouldBe(Now + TimeSpan.FromHours(24));
        issue.TrimBefore.ShouldBe(Now - TimeSpan.FromDays(30));
        issue.Hash.Length.ShouldBe(32);
        _throttle.Allowance(Now).ShouldBe(1, "one slot of the hour was used");
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-3/S1")]
    public async Task Resend_AfterTheCooldown_Issues()
    {
        Account();
        History(last: Now - TimeSpan.FromSeconds(60), inWindow: 1, oldest: Now - TimeSpan.FromSeconds(60));
        IssueWorks();
        SenderReturns(EmailSendResult.Sent());

        var result = await Service().IssueAsync(_user, EmailVerificationOrigin.Resend, Ct);

        result.Status.ShouldBe(EmailVerificationIssueStatus.Sent);
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-3/S2")]
    public async Task Resend_Within59Seconds_IsRefusedWithTheExactRetryTime_AndTheThrottleIsNotTouched()
    {
        var last = Now - TimeSpan.FromSeconds(59);
        Account();
        History(last, inWindow: 1, oldest: last);
        using var refused = _audit.Collect("auth.email_verification.resend_refused");

        var result = await Service().IssueAsync(_user, EmailVerificationOrigin.Resend, Ct);

        result.ShouldBe(new EmailVerificationIssueResult(EmailVerificationIssueStatus.Cooldown, last + TimeSpan.FromSeconds(60)));
        _throttle.Allowance(Now).ShouldBe(2, "no slot was consumed");
        _store.Verify(s => s.IssueAsync(It.IsAny<Guid>(), It.IsAny<byte[]>(), It.IsAny<DateTimeOffset>(), It.IsAny<DateTimeOffset>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Never);
        _rolledBack.ShouldBe(1);
        refused.GetMeasurementSnapshot().ShouldHaveSingleItem().Tags["reason"].ShouldBe("cooldown");
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-3/S3")]
    public async Task Resend_ThirdRowInTheHourIsFine_FourthIsRefusedWithTheRetryTime()
    {
        _options.MaxPerHour = 3;
        var oldest = Now - TimeSpan.FromMinutes(50);
        Account();
        History(last: Now - TimeSpan.FromMinutes(5), inWindow: 2, oldest: oldest);
        IssueWorks();
        SenderReturns(EmailSendResult.Sent());
        (await Service().IssueAsync(_user, EmailVerificationOrigin.Resend, Ct)).Status.ShouldBe(EmailVerificationIssueStatus.Sent);

        var store = new Mock<IEmailVerificationStore>(MockBehavior.Strict);
        store.Setup(s => s.LockAccountAsync(_user, It.IsAny<CancellationToken>())).ReturnsAsync(new VerificationAccount(Address, false));
        store.Setup(s => s.GetHistoryAsync(_user, It.IsAny<DateTimeOffset>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new VerificationHistory(Now - TimeSpan.FromMinutes(5), 3, oldest));
        var service = new EmailVerificationService(
            store.Object, _transactions.Object, _tokens.Object, _sender.Object, _throttle, _sendBudget, _sendLog, _backlog, Options.Create(_options),
            Options.Create(_emailOptions), _identity.UserManager, TestRemoval.Off(), _time, _audit.Audit, _audit.LoggerFactory.CreateLogger<EmailVerificationService>());

        var result = await service.IssueAsync(_user, EmailVerificationOrigin.Resend, Ct);

        result.ShouldBe(new EmailVerificationIssueResult(EmailVerificationIssueStatus.HourlyLimit, oldest + TimeSpan.FromHours(1)));
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-3/S6")]
    public async Task ConfirmedUser_GetsAlreadyVerified_AndNoMail()
    {
        Account(confirmed: true);

        var result = await Service().IssueAsync(_user, EmailVerificationOrigin.Resend, Ct);

        result.Status.ShouldBe(EmailVerificationIssueStatus.AlreadyVerified);
        _sender.Verify(s => s.SendAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()), Times.Never);
        _throttle.Allowance(Now).ShouldBe(2);
    }

    [Theory]
    [Trait("AC", "FEAT-013/US-3/S6")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UnknownUserOrMissingAddress_IsUserNotFound(bool userExists)
    {
        _store.Setup(s => s.LockAccountAsync(_user, It.IsAny<CancellationToken>()))
            .ReturnsAsync(userExists ? new VerificationAccount(null, false) : null);

        var result = await Service().IssueAsync(_user, EmailVerificationOrigin.Resend, Ct);

        result.Status.ShouldBe(EmailVerificationIssueStatus.UserNotFound);
    }

    [Theory]
    [Trait("AC", "FEAT-013/US-1/S2")]
    [InlineData(EmailVerificationOrigin.Registration)]
    [InlineData(EmailVerificationOrigin.Resend)]
    public async Task BudgetExhausted_WritesNoRow_AndConsumesNoCounter(EmailVerificationOrigin origin)
    {
        Account();
        History(last: null);
        _throttle.TryAcquire(Now).ShouldBeTrue();
        _throttle.TryAcquire(Now.AddSeconds(1)).ShouldBeTrue();
        using var issued = _audit.Collect("auth.email_verification.issued");

        var result = await Service().IssueAsync(_user, origin, Ct);

        result.Status.ShouldBe(EmailVerificationIssueStatus.BudgetExhausted);
        _store.Verify(s => s.IssueAsync(It.IsAny<Guid>(), It.IsAny<byte[]>(), It.IsAny<DateTimeOffset>(), It.IsAny<DateTimeOffset>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Never);
        _sender.Verify(s => s.SendAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()), Times.Never);
        issued.GetMeasurementSnapshot().ShouldHaveSingleItem().Tags["outcome"].ShouldBe("budget_exhausted");
        _audit.Logs.GetSnapshot().ShouldContain(record => record.Id.Id == 3802);
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-1/S6")]
    public async Task BacklogFlag_KeepsTheLastHourlySendForTheDeletionMail()
    {
        Account();
        IssueWorks();
        SenderReturns(EmailSendResult.Sent());
        _throttle.TryAcquire(Now.AddSeconds(-5)).ShouldBeTrue();

        _backlog.SetWaitingForBudget(true);
        (await Service().IssueAsync(_user, EmailVerificationOrigin.Registration, Ct)).Status.ShouldBe(EmailVerificationIssueStatus.BudgetExhausted);
        _throttle.Allowance(Now).ShouldBe(1, "the deletion mail can still use it");

        _backlog.SetWaitingForBudget(false);
        (await Service().IssueAsync(_user, EmailVerificationOrigin.Registration, Ct)).Status.ShouldBe(EmailVerificationIssueStatus.Sent);
        _throttle.Allowance(Now).ShouldBe(0);
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-1/S3")]
    public async Task ProviderThrottled_PausesTheBudget_AndKeepsTheRow()
    {
        Account();
        IssueWorks();
        SenderReturns(EmailSendResult.Throttled(TimeSpan.FromMinutes(3)));

        var result = await Service().IssueAsync(_user, EmailVerificationOrigin.Registration, Ct);

        result.Status.ShouldBe(EmailVerificationIssueStatus.NotSent);
        _committed.ShouldBe(1, "the row stays");
        _throttle.Allowance(Now.AddMinutes(2)).ShouldBe(0);
        _throttle.NextAvailableAt(Now).ShouldBe(Now.AddMinutes(3));
    }

    [Theory]
    [Trait("AC", "FEAT-013/US-1/S3")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ProviderFailure_IsNotSent_RowKept_AndCodeOnlyIsLogged(bool permanent)
    {
        Account();
        IssueWorks();
        SenderReturns(permanent ? EmailSendResult.PermanentFailure("InvalidRecipient") : EmailSendResult.TransientFailure("ServiceUnavailable"));
        using var issued = _audit.Collect("auth.email_verification.issued");

        var result = await Service().IssueAsync(_user, EmailVerificationOrigin.Registration, Ct);

        result.Status.ShouldBe(EmailVerificationIssueStatus.NotSent);
        _committed.ShouldBe(1);
        issued.GetMeasurementSnapshot().ShouldHaveSingleItem().Tags["outcome"].ShouldBe("provider_failed");
        _audit.Logs.GetSnapshot().Single(record => record.Id.Id == 3804).Message.ShouldContain(permanent ? "InvalidRecipient" : "ServiceUnavailable");
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-1/S3")]
    public async Task SenderThatThrows_IsNotSent_AndNothingOfTheExceptionIsLogged()
    {
        Account();
        IssueWorks();
        _sender.Setup(s => s.SendAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException($"boom for {Address} with {Token}"));

        var result = await Service().IssueAsync(_user, EmailVerificationOrigin.Registration, Ct);

        result.Status.ShouldBe(EmailVerificationIssueStatus.NotSent);
        _committed.ShouldBe(1);
        AssertNothingSensitiveLogged();
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-1/S3")]
    public async Task SendTimeout_IsNotSent_RowKept_AndCountedAsTimeout()
    {
        Account();
        IssueWorks();
        _sender.Setup(s => s.SendAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .Returns(async (EmailMessage _, CancellationToken ct) =>
            {
                _time.Advance(TimeSpan.FromSeconds(6));
                await Task.Delay(Timeout.Infinite, ct);
                return EmailSendResult.Sent();
            });
        using var issued = _audit.Collect("auth.email_verification.issued");

        var result = await Service().IssueAsync(_user, EmailVerificationOrigin.Registration, Ct);

        result.Status.ShouldBe(EmailVerificationIssueStatus.NotSent);
        _committed.ShouldBe(1);
        issued.GetMeasurementSnapshot().ShouldHaveSingleItem().Tags["outcome"].ShouldBe("timeout");
        _audit.Logs.GetSnapshot().ShouldContain(record => record.Id.Id == 3805);
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-1/S3")]
    public async Task RequestCancellation_Propagates()
    {
        Account();
        IssueWorks();
        using var cancel = new CancellationTokenSource();
        _sender.Setup(s => s.SendAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .Returns(async (EmailMessage _, CancellationToken ct) =>
            {
                await cancel.CancelAsync();
                ct.ThrowIfCancellationRequested();
                return EmailSendResult.Sent();
            });

        await Should.ThrowAsync<OperationCanceledException>(() => Service().IssueAsync(_user, EmailVerificationOrigin.Registration, cancel.Token));
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-1/S3")]
    public async Task MissingWebBaseUrl_IsNotSent_WithoutCallingTheProvider()
    {
        _emailOptions.WebBaseUrl = null;
        Account();
        IssueWorks();

        var result = await Service().IssueAsync(_user, EmailVerificationOrigin.Registration, Ct);

        result.Status.ShouldBe(EmailVerificationIssueStatus.NotSent);
        _sender.Verify(s => s.SendAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-013/NFR-Privacy")]
    public async Task NothingSensitive_IsLoggedOrTagged_AcrossTheOutcomes()
    {
        Account();
        IssueWorks();
        SenderReturns(EmailSendResult.TransientFailure("Down"));
        using var issued = _audit.Collect("auth.email_verification.issued");

        await Service().IssueAsync(_user, EmailVerificationOrigin.Registration, Ct);

        AssertNothingSensitiveLogged();
        issued.GetMeasurementSnapshot().SelectMany(m => m.Tags.Values).Select(v => v?.ToString()).ShouldAllBe(v => v != null && !v.Contains("example.test", StringComparison.Ordinal) && !v.Contains(Token, StringComparison.Ordinal));
    }

    private void AssertNothingSensitiveLogged()
    {
        var hash = Convert.ToHexString(EmailVerificationTokenHasher.HashToken(Token));
        foreach (var record in _audit.Logs.GetSnapshot())
        {
            var text = record.Message + string.Join(' ', record.StructuredState?.Select(pair => pair.Value) ?? []);
            text.ShouldNotContain(Address);
            text.ShouldNotContain("example.test");
            text.ShouldNotContain(Token);
            text.ShouldNotContain(hash, Case.Insensitive);
            text.ShouldNotContain("verify-email");
            record.Exception.ShouldBeNull();
        }
    }
}
