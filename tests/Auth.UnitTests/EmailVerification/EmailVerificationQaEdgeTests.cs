using AIAnimalFind.Email;
using Auth.Api.Features.EmailVerification;
using Auth.Infrastructure.DeletionConfirmations;
using Auth.Infrastructure.EmailVerification;
using Auth.Infrastructure.Identity;
using Auth.Infrastructure.Persistence;
using Auth.UnitTests.TestSupport;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace Auth.UnitTests.EmailVerification;

/// <summary>QA edge cases of FEAT-013 around time boundaries, rule precedence and token shape (added in the QA stage).</summary>
public sealed class EmailVerificationQaEdgeTests : IDisposable
{
    private const string Token = "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA";

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 11, 1, 12, 0, 0, TimeSpan.Zero));
    private readonly Mock<IEmailVerificationStore> _store = new(MockBehavior.Strict);
    private readonly Mock<ITransactionRunner> _transactions = new(MockBehavior.Strict);
    private readonly AuditHarness _audit = new();
    private readonly TestIdentity _identity = TestIdentity.Create();
    private readonly AppUser _user;

    public EmailVerificationQaEdgeTests()
    {
        _user = new AppUser { Id = Guid.NewGuid(), UserName = "qa@example.test", Email = "qa@example.test", EmailConfirmed = false, SecurityStamp = "stamp", CreatedAt = _time.GetUtcNow() };
        _identity.Store.Seed(_user);
        _transactions.Setup(t => t.RunAsync(It.IsAny<Func<CancellationToken, Task<bool>>>(), It.IsAny<CancellationToken>()))
            .Returns(async (Func<CancellationToken, Task<bool>> operation, CancellationToken ct) => await operation(ct));
    }

    public void Dispose()
    {
        _audit.Dispose();
        _identity.Dispose();
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private EmailVerificationService Service() => new(
        _store.Object,
        _transactions.Object,
        Mock.Of<IEmailVerificationTokenGenerator>(MockBehavior.Strict),
        Mock.Of<IEmailSender>(MockBehavior.Strict),
        new EmailSendThrottle(Options.Create(new EmailSendBudgetOptions())),
        new FakeSendBudget(),
        new FakeEmailSendLog(),
        new DeletionConfirmationBacklog(),
        Options.Create(new EmailVerificationOptions()),
        Options.Create(new EmailSenderOptions { WebBaseUrl = "https://app.example.test" }),
        _identity.UserManager,
        TestRemoval.Off(),
        _time,
        _audit.Audit,
        _audit.LoggerFactory.CreateLogger<EmailVerificationService>());

    [Fact]
    [Trait("AC", "FEAT-013/US-2/S1")]
    public async Task Confirm_LinkThatExpiresInOneSecond_IsStillValid()
    {
        var link = new VerificationLink(Guid.NewGuid(), _user.Id, _time.GetUtcNow().AddSeconds(1), null, null);
        _store.Setup(s => s.FindLinkAsync(It.IsAny<byte[]>(), It.IsAny<CancellationToken>())).ReturnsAsync(link);
        _store.Setup(s => s.ConsumeAsync(link.Id, It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);

        (await Service().ConfirmAsync(Token, Ct)).ShouldBe(EmailVerificationConfirmResult.Verified);
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-3/S2")]
    public async Task Resend_CooldownAndHourlyCapBothApply_ReportsTheCooldownFirst()
    {
        var now = _time.GetUtcNow();
        var last = now - TimeSpan.FromSeconds(10);
        _store.Setup(s => s.LockAccountAsync(_user.Id, It.IsAny<CancellationToken>())).ReturnsAsync(new VerificationAccount("qa@example.test", false));
        _store.Setup(s => s.GetHistoryAsync(_user.Id, It.IsAny<DateTimeOffset>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new VerificationHistory(last, 3, now - TimeSpan.FromMinutes(40)));

        var result = await Service().IssueAsync(_user.Id, EmailVerificationOrigin.Resend, Ct);

        result.Status.ShouldBe(EmailVerificationIssueStatus.Cooldown);
        result.RetryAt.ShouldBe(last + TimeSpan.FromSeconds(60));
    }

    [Theory]
    [Trait("AC", "FEAT-013/US-2/S4")]
    [InlineData("ééééééééééééééééééééééééééééééééééééééééééé")]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA١")]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA\r\n")]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA\0")]
    public void Validator_RejectsNonAsciiAndControlCharactersOfTheRightLength(string token)
    {
        token.Length.ShouldBe(43);

        new ConfirmEmailVerificationRequestValidator().Validate(new ConfirmEmailVerificationRequest(token)).IsValid.ShouldBeFalse();
    }
}
