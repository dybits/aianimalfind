using AIAnimalFind.Email;
using Auth.Infrastructure.DeletionConfirmations;
using Auth.Infrastructure.EmailVerification;
using Auth.Infrastructure.Persistence;
using Auth.UnitTests.TestSupport;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace Auth.UnitTests.EmailVerification;

/// <summary>SEC-013-01: a resend never takes the last hourly send of the shared budget; a per-account daily cap; the start-up budget check.</summary>
public sealed class EmailVerificationSharedBudgetTests : IDisposable
{
    private const string Address = "secret.person@example.test";
    private const string Token = "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA";

    private static readonly Guid _user = Guid.Parse("11111111-2222-3333-4444-555555555555");

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 11, 1, 12, 0, 0, TimeSpan.Zero));
    private readonly Mock<IEmailVerificationStore> _store = new(MockBehavior.Strict);
    private readonly Mock<ITransactionRunner> _transactions = new(MockBehavior.Strict);
    private readonly Mock<IEmailVerificationTokenGenerator> _tokens = new(MockBehavior.Strict);
    private readonly Mock<IEmailSender> _sender = new(MockBehavior.Strict);
    private readonly DeletionConfirmationBacklog _backlog = new();
    private readonly FakeSendBudget _sendBudget = new();
    private readonly FakeEmailSendLog _sendLog = new();
    private readonly EmailVerificationOptions _options = new() { MaxPerHour = 2 };
    private readonly EmailSenderOptions _emailOptions = new() { WebBaseUrl = "https://app.example.test" };
    private readonly EmailSendThrottle _throttle = new(Options.Create(new EmailSendBudgetOptions { MaxPerMinute = 5, MaxPerHour = 2 }));
    private readonly AuditHarness _audit = new();
    private readonly TestIdentity _identity = TestIdentity.Create();

    public EmailVerificationSharedBudgetTests()
    {
        _transactions.Setup(t => t.RunAsync(It.IsAny<Func<CancellationToken, Task<bool>>>(), It.IsAny<CancellationToken>()))
            .Returns(async (Func<CancellationToken, Task<bool>> operation, CancellationToken ct) => await operation(ct));
        _tokens.Setup(t => t.Generate()).Returns(Token);
        _store.Setup(s => s.LockAccountAsync(_user, It.IsAny<CancellationToken>())).ReturnsAsync(new VerificationAccount(Address, false));
        _store.Setup(s => s.IssueAsync(_user, It.IsAny<byte[]>(), It.IsAny<DateTimeOffset>(), It.IsAny<DateTimeOffset>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Guid.NewGuid());
        _sender.Setup(s => s.SendAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>())).ReturnsAsync(EmailSendResult.Sent());
    }

    public void Dispose()
    {
        _audit.Dispose();
        _identity.Dispose();
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private DateTimeOffset Now => _time.GetUtcNow();

    private EmailVerificationService Service() => new(
        _store.Object, _transactions.Object, _tokens.Object, _sender.Object, _throttle, _sendBudget, _sendLog, _backlog, Options.Create(_options),
        Options.Create(_emailOptions), _identity.UserManager, TestRemoval.Off(), _time, _audit.Audit, _audit.LoggerFactory.CreateLogger<EmailVerificationService>());

    private void History(int inDay, DateTimeOffset? oldestInDay = null, int inHour = 0) =>
        _store.Setup(s => s.GetHistoryAsync(_user, It.IsAny<DateTimeOffset>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new VerificationHistory(
                inDay == 0 ? null : Now - TimeSpan.FromMinutes(30), inHour, inHour == 0 ? null : Now - TimeSpan.FromMinutes(30), inDay, oldestInDay));

    [Fact]
    [Trait("AC", "FEAT-013/US-3/S4")]
    public async Task Resend_WhenOnlyTheLastHourlySendIsLeft_IsRefused_AsUnavailable_AndTaggedBudgetReserve()
    {
        History(inDay: 1);
        _throttle.TryAcquire(Now.AddMinutes(-10)).ShouldBeTrue();
        using var refused = _audit.Collect("auth.email_verification.resend_refused");

        var result = await Service().IssueAsync(_user, EmailVerificationOrigin.Resend, Ct);

        result.Status.ShouldBe(EmailVerificationIssueStatus.BudgetExhausted);
        _throttle.Allowance(Now).ShouldBe(1, "the last send is still there for a registration");
        _store.Verify(s => s.IssueAsync(It.IsAny<Guid>(), It.IsAny<byte[]>(), It.IsAny<DateTimeOffset>(), It.IsAny<DateTimeOffset>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Never);
        refused.GetMeasurementSnapshot().ShouldHaveSingleItem().Tags["reason"].ShouldBe("budget_reserve");
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-3/S4")]
    public async Task Registration_TakesTheLastHourlySend_WhichAResendMustLeave()
    {
        _throttle.TryAcquire(Now.AddMinutes(-10)).ShouldBeTrue();

        var result = await Service().IssueAsync(_user, EmailVerificationOrigin.Registration, Ct);

        result.Status.ShouldBe(EmailVerificationIssueStatus.Sent);
        _throttle.Allowance(Now).ShouldBe(0);
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-3/S4")]
    public async Task Resend_WithAFreshHour_TakesTheFirstSend()
    {
        History(inDay: 1);

        var result = await Service().IssueAsync(_user, EmailVerificationOrigin.Resend, Ct);

        result.Status.ShouldBe(EmailVerificationIssueStatus.Sent);
        _throttle.Allowance(Now).ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-3/S4")]
    public async Task Resend_WithTheDeletionBacklog_NeedsTwoFreeSends_ReserveAddsUp()
    {
        History(inDay: 1);
        _backlog.SetWaitingForBudget(true);

        (await Service().IssueAsync(_user, EmailVerificationOrigin.Resend, Ct)).Status.ShouldBe(EmailVerificationIssueStatus.BudgetExhausted);
        _throttle.Allowance(Now).ShouldBe(2, "nothing was consumed");

        _backlog.SetWaitingForBudget(false);
        (await Service().IssueAsync(_user, EmailVerificationOrigin.Resend, Ct)).Status.ShouldBe(EmailVerificationIssueStatus.Sent);
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-3/S4")]
    public async Task Resend_RefusedByAPausedBudget_IsNotTaggedAsReserve()
    {
        History(inDay: 1);
        _throttle.PauseUntil(Now.AddMinutes(5));
        using var refused = _audit.Collect("auth.email_verification.resend_refused");

        var result = await Service().IssueAsync(_user, EmailVerificationOrigin.Resend, Ct);

        result.Status.ShouldBe(EmailVerificationIssueStatus.BudgetExhausted);
        refused.GetMeasurementSnapshot().ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-3/S3")]
    public async Task Resend_AtTheDailyCap_IsRefusedWithTheTimeTheOldestRowLeavesTheDay_AndTaggedDailyCap()
    {
        var oldest = Now - TimeSpan.FromHours(20);
        History(inDay: 5, oldestInDay: oldest);
        using var refused = _audit.Collect("auth.email_verification.resend_refused");

        var result = await Service().IssueAsync(_user, EmailVerificationOrigin.Resend, Ct);

        result.ShouldBe(new EmailVerificationIssueResult(EmailVerificationIssueStatus.DailyLimit, oldest + TimeSpan.FromHours(24)));
        _throttle.Allowance(Now).ShouldBe(2, "no budget was touched");
        refused.GetMeasurementSnapshot().ShouldHaveSingleItem().Tags["reason"].ShouldBe("daily_cap");
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-3/S3")]
    public async Task Resend_OneBelowTheDailyCap_IsAllowed()
    {
        History(inDay: 4, oldestInDay: Now - TimeSpan.FromHours(20));

        (await Service().IssueAsync(_user, EmailVerificationOrigin.Resend, Ct)).Status.ShouldBe(EmailVerificationIssueStatus.Sent);
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-3/S3")]
    public async Task Registration_IsNotCountedAgainstTheDailyCap()
    {
        var result = await Service().IssueAsync(_user, EmailVerificationOrigin.Registration, Ct);

        result.Status.ShouldBe(EmailVerificationIssueStatus.Sent);
        _store.Verify(s => s.GetHistoryAsync(It.IsAny<Guid>(), It.IsAny<DateTimeOffset>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-3/S3")]
    public async Task Resend_AsksTheStoreForTheHourAndTheDayWindow()
    {
        History(inDay: 1);

        await Service().IssueAsync(_user, EmailVerificationOrigin.Resend, Ct);

        _store.Verify(s => s.GetHistoryAsync(_user, Now - TimeSpan.FromHours(1), Now - TimeSpan.FromHours(24), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [Trait("AC", "FEAT-013/BR-3")]
    [InlineData(0, 3, false)]
    [InlineData(51, 3, false)]
    [InlineData(1, 3, false)]
    [InlineData(2, 3, false)]
    [InlineData(3, 3, true)]
    [InlineData(50, 3, true)]
    public void Options_MaxPerDay_IsOneToFifty_AndAtLeastMaxPerHour(int perDay, int perHour, bool valid)
    {
        var result = new EmailVerificationOptionsValidator().Validate(null, new EmailVerificationOptions { MaxPerDay = perDay, MaxPerHour = perHour });

        result.Succeeded.ShouldBe(valid);
        if (!valid)
        {
            result.Failures.ShouldHaveSingleItem().ShouldStartWith("EmailVerification:MaxPerDay ");
        }
    }

    [Theory]
    [Trait("AC", "FEAT-013/BR-3")]
    [InlineData(23, false)]
    [InlineData(24, true)]
    public void Options_TokenRetentionUnder24Hours_IsRefused_SoTheDailyCapCannotBeTrimmedAway(int retentionHours, bool valid)
    {
        var options = new EmailVerificationOptions { LinkLifetime = TimeSpan.FromMinutes(5), TokenRetention = TimeSpan.FromHours(retentionHours) };

        var result = new EmailVerificationOptionsValidator().Validate(null, options);

        result.Succeeded.ShouldBe(valid);
    }

    [Theory]
    [Trait("AC", "FEAT-013/BR-3")]
    [InlineData(2, 2, true)]
    [InlineData(1, 2, true)]
    [InlineData(3, 2, false)]
    [InlineData(3, 0, true)]
    public void Options_PerAccountHourlyCap_MustNotExceedTheProcessEmailBudget_NamingOnlyTheKeys(int perAccount, int process, bool valid)
    {
        var validator = new EmailVerificationBudgetValidator(Config(process));

        var result = validator.Validate(null, new EmailVerificationOptions { MaxPerHour = perAccount });

        result.Succeeded.ShouldBe(valid);
        if (!valid)
        {
            result.Failures.ShouldHaveSingleItem().ShouldBe("EmailVerification:MaxPerHour must not exceed Email:MaxPerHour.");
        }
    }

    [Fact]
    [Trait("AC", "FEAT-013/BR-3")]
    public void TheShippedSettings_AreValid_AndFitAuthsProcessBudget()
    {
        var path = Path.Combine(FindRepository(), "src", "Services", "Auth", "Auth.Api", "appsettings.json");
        using var document = System.Text.Json.JsonDocument.Parse(File.ReadAllText(path));
        var verification = document.RootElement.GetProperty("EmailVerification");
        var options = new EmailVerificationOptions
        {
            MaxPerHour = verification.GetProperty("MaxPerHour").GetInt32(),
            MaxPerDay = verification.GetProperty("MaxPerDay").GetInt32(),
            TokenRetention = TimeSpan.Parse(verification.GetProperty("TokenRetention").GetString()!, System.Globalization.CultureInfo.InvariantCulture),
        };
        var budget = new EmailSendBudgetOptions { MaxPerHour = document.RootElement.GetProperty("Email").GetProperty("MaxPerHour").GetInt32() };

        new EmailVerificationOptionsValidator().Validate(null, options).Succeeded.ShouldBeTrue();
        new EmailVerificationBudgetValidator(Config(budget.MaxPerHour)).Validate(null, options).Succeeded.ShouldBeTrue();
        options.MaxPerDay.ShouldBe(5);
    }

    private static IConfiguration Config(int processBudget) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Email:MaxPerHour"] = processBudget.ToString(System.Globalization.CultureInfo.InvariantCulture) })
            .Build();

    [Fact]
    [Trait("AC", "FEAT-013/BR-3")]
    public void Options_AbsentProcessBudget_UsesItsDefault()
    {
        var empty = new ConfigurationBuilder().Build();

        new EmailVerificationBudgetValidator(empty).Validate(null, new EmailVerificationOptions { MaxPerHour = 2 }).Succeeded.ShouldBeTrue();
        new EmailVerificationBudgetValidator(empty).Validate(null, new EmailVerificationOptions { MaxPerHour = 3 }).Succeeded.ShouldBeFalse();
    }

    private static string FindRepository()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "AIAnimalFind.slnx")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }
}
