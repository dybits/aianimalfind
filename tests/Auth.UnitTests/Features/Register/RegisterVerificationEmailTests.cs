using System.Text.Json;
using Auth.Api.Features.CurrentUser;
using Auth.Api.Features.Register;
using Auth.Infrastructure.EmailVerification;
using Auth.Infrastructure.Persistence;
using Auth.UnitTests.TestSupport;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace Auth.UnitTests.Features.Register;

/// <summary>Registration sends the first verification link in the same request and reports it (FEAT-013 T8, ADR-0025); the mail never fails the registration.</summary>
public sealed class RegisterVerificationEmailTests : IDisposable
{
    private const string Password = "Sunny-Meadow-42";

    private readonly AuditHarness _audit = new();
    private readonly TestIdentity _identity;
    private readonly Mock<IEmailVerificationService> _verification = new(MockBehavior.Strict);
    private readonly Mock<IUniqueConstraintDetector> _constraints = new();
    private readonly List<string> _journal = [];
    private readonly RegisterHandler _handler;

    public RegisterVerificationEmailTests()
    {
        _identity = TestIdentity.Create(loggerFactory: _audit.LoggerFactory);
        _handler = new RegisterHandler(
            _identity.UserManager, _identity.Transactions, _constraints.Object, new FakeTimeProvider(DateTimeOffset.UtcNow), _audit.Audit, new FakeLogger<RegisterHandler>(), _verification.Object, TestRemoval.Off());
    }

    public void Dispose()
    {
        _identity.Dispose();
        _audit.Dispose();
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private Task<Results<Created<RegisterResponse>, ValidationProblem, ProblemHttpResult>> RegisterAsync(string email = "anna.k@example.com", string password = Password) =>
        _handler.HandleAsync(new RegisterRequest(email, password), Ct);

    private void IssueReturns(EmailVerificationIssueStatus status) =>
        _verification.Setup(v => v.IssueAsync(It.IsAny<Guid>(), EmailVerificationOrigin.Registration, It.IsAny<CancellationToken>()))
            .Callback(() => _journal.Add("issue:users=" + _identity.Store.Users.Count))
            .ReturnsAsync(new EmailVerificationIssueResult(status));

    [Fact]
    [Trait("AC", "FEAT-013/US-1/S1")]
    public async Task Registration_WhenTheMailIsSent_Returns201WithVerificationEmailSent()
    {
        IssueReturns(EmailVerificationIssueStatus.Sent);

        var result = await RegisterAsync();

        var body = result.Result.ShouldBeOfType<Created<RegisterResponse>>().Value.ShouldNotBeNull();
        body.VerificationEmail.ShouldBe(VerificationEmailOutcome.Sent);
        _verification.Verify(v => v.IssueAsync(body.Id, EmailVerificationOrigin.Registration, It.IsAny<CancellationToken>()), Times.Once);
        _identity.Store.Users.Single().EmailConfirmed.ShouldBeFalse();
    }

    [Theory]
    [Trait("AC", "FEAT-013/US-1/S2")]
    [InlineData(EmailVerificationIssueStatus.NotSent)]
    [InlineData(EmailVerificationIssueStatus.BudgetExhausted)]
    [InlineData(EmailVerificationIssueStatus.Cooldown)]
    [InlineData(EmailVerificationIssueStatus.HourlyLimit)]
    [InlineData(EmailVerificationIssueStatus.AlreadyVerified)]
    [InlineData(EmailVerificationIssueStatus.UserNotFound)]
    public async Task Registration_WhenNothingWasSent_StillReturns201WithNotSent(EmailVerificationIssueStatus status)
    {
        IssueReturns(status);

        var result = await RegisterAsync();

        result.Result.ShouldBeOfType<Created<RegisterResponse>>().Value!.VerificationEmail.ShouldBe(VerificationEmailOutcome.NotSent);
        _identity.Store.Users.ShouldHaveSingleItem();
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-1/S3")]
    public async Task Registration_WhenTheMailPathThrows_StillReturns201NotSent_AndLogsOnlyCodes()
    {
        _verification.Setup(v => v.IssueAsync(It.IsAny<Guid>(), It.IsAny<EmailVerificationOrigin>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("boom for anna.k@example.com"));

        var result = await RegisterAsync();

        result.Result.ShouldBeOfType<Created<RegisterResponse>>().Value!.VerificationEmail.ShouldBe(VerificationEmailOutcome.NotSent);
        _identity.Store.Users.ShouldHaveSingleItem();
        _audit.Logs.GetSnapshot().ShouldAllBe(record => !record.Message.Contains("anna.k@example.com", StringComparison.Ordinal) || record.Id.Id == 1001);
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-1/S3")]
    public async Task Registration_WhenTheRequestIsCancelledDuringTheMail_Propagates()
    {
        using var cancel = new CancellationTokenSource();
        _verification.Setup(v => v.IssueAsync(It.IsAny<Guid>(), It.IsAny<EmailVerificationOrigin>(), It.IsAny<CancellationToken>()))
            .Returns(async (Guid _, EmailVerificationOrigin _, CancellationToken ct) =>
            {
                await cancel.CancelAsync();
                ct.ThrowIfCancellationRequested();
                return new EmailVerificationIssueResult(EmailVerificationIssueStatus.Sent);
            });

        await Should.ThrowAsync<OperationCanceledException>(() => _handler.HandleAsync(new RegisterRequest("anna.k@example.com", Password), cancel.Token));
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-1/S4")]
    public async Task DuplicateAddress_HeldByAnUnverifiedAccount_Is409_NoMail_AccountUntouched()
    {
        IssueReturns(EmailVerificationIssueStatus.Sent);
        await RegisterAsync();
        _journal.Clear();
        var before = _identity.Store.Users.Single();
        var stamp = before.SecurityStamp;
        var hash = before.PasswordHash;

        var result = await RegisterAsync("ANNA.K@example.com", "Another-Pass-77");

        result.Result.ShouldBeOfType<ProblemHttpResult>().StatusCode.ShouldBe(409);
        _journal.ShouldBeEmpty("IssueAsync is never called for a duplicate");
        var after = _identity.Store.Users.ShouldHaveSingleItem();
        after.EmailConfirmed.ShouldBeFalse();
        after.SecurityStamp.ShouldBe(stamp);
        after.PasswordHash.ShouldBe(hash);
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-1/S4")]
    public async Task InvalidPassword_Gives400_AndNeverIssues()
    {
        var result = await RegisterAsync(password: "short");

        result.Result.ShouldBeOfType<ValidationProblem>();
        _verification.Verify(v => v.IssueAsync(It.IsAny<Guid>(), It.IsAny<EmailVerificationOrigin>(), It.IsAny<CancellationToken>()), Times.Never);
        _identity.Store.Users.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-1/S1")]
    public async Task Issue_IsCalledOnlyAfterTheAccountIsCommitted()
    {
        IssueReturns(EmailVerificationIssueStatus.Sent);

        await RegisterAsync();

        _journal.ShouldBe(["issue:users=1"], "the account was already stored when the mail path ran");
        _identity.Transactions.Runs.ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-1/S1")]
    public async Task ResponseJson_UsesCamelCaseAndAStringValue_AndNoLink()
    {
        IssueReturns(EmailVerificationIssueStatus.Sent);

        var body = (await RegisterAsync()).Result.ShouldBeOfType<Created<RegisterResponse>>().Value!;
        var json = JsonSerializer.Serialize(body, JsonSerializerOptions.Web);

        json.ShouldContain("\"verificationEmail\":\"Sent\"");
        json.ShouldNotContain("verify-email");
    }

    [Theory]
    [Trait("AC", "FEAT-013/US-4/S1")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Me_ReportsWhetherTheAddressIsVerified(bool confirmed)
    {
        var anna = await _identity.AddUserAsync("anna.k@example.com", Password);
        anna.EmailConfirmed = confirmed;
        var me = new MeHandler(_identity.UserManager, TestRemoval.Off());

        var result = await me.HandleAsync(TestPrincipals.Authenticated(anna.Id, anna.Email!, "User"), Ct);

        var body = result.Result.ShouldBeOfType<Ok<MeResponse>>().Value!;
        body.EmailVerified.ShouldBe(confirmed);
        JsonSerializer.Serialize(body, JsonSerializerOptions.Web).ShouldContain($"\"emailVerified\":{(confirmed ? "true" : "false")}");
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-1/S5")]
    public async Task GoogleSignIn_ThatCreatesAnAccount_SendsNoVerificationMail_AndIsVerified()
    {
        using var flow = new AuthFlowFixture();
        flow.Identity.Store.ShouldNotBeNull();

        await flow.GoogleSignInAsync();

        flow.SentMail.ShouldBeEmpty();
        flow.VerificationStore.Rows.ShouldBeEmpty();
        flow.Identity.Store.Users.Single().EmailConfirmed.ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-1/S1")]
    public async Task RealService_RegistrationSendsOneMailWithOneLink_AndAnUnverifiedAccount()
    {
        using var flow = new AuthFlowFixture();

        var result = await flow.Register.HandleAsync(new RegisterRequest("anna.k@example.com", Password), Ct);

        result.Result.ShouldBeOfType<Created<RegisterResponse>>().Value!.VerificationEmail.ShouldBe(VerificationEmailOutcome.Sent);
        var mail = flow.SentMail.ShouldHaveSingleItem();
        mail.To.ShouldBe("anna.k@example.com");
        mail.Text.Split("https://app.example.test/verify-email?token=").Length.ShouldBe(2);
        flow.VerificationStore.Rows.ShouldHaveSingleItem();
    }
}
