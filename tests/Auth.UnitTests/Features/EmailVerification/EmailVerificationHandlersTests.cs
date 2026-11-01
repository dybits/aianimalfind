using System.Security.Claims;
using Auth.Api.Features.EmailVerification;
using Auth.Api.Hosting;
using Auth.Infrastructure.EmailVerification;
using Auth.UnitTests.TestSupport;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace Auth.UnitTests.Features.EmailVerification;

/// <summary>The confirm and resend handlers of e-mail verification (FEAT-013 T9): the mapping of every service result, the sub-only account, the problem shapes.</summary>
public sealed class EmailVerificationHandlersTests
{
    private const string Token = "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA";

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 11, 1, 12, 0, 0, TimeSpan.Zero));
    private readonly Mock<IEmailVerificationService> _service = new(MockBehavior.Strict);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private ConfirmEmailVerificationHandler Confirm() => new(_service.Object, new FakeLogger<ConfirmEmailVerificationHandler>());

    private ResendEmailVerificationHandler Resend() => new(_service.Object, _time, new FakeLogger<ResendEmailVerificationHandler>());

    private static async Task<(int Status, string Body, IHeaderDictionary Headers)> ExecuteAsync(IResult result)
    {
        var context = new DefaultHttpContext();
        context.RequestServices = new ServiceCollection().AddLogging().AddProblemDetails().BuildServiceProvider();
        context.Response.Body = new MemoryStream();
        await result.ExecuteAsync(context);
        context.Response.Body.Position = 0;
        using var reader = new StreamReader(context.Response.Body);
        return (context.Response.StatusCode, await reader.ReadToEndAsync(Ct), context.Response.Headers);
    }

    // ---- confirm ---------------------------------------------------------------------------------------------------------

    [Theory]
    [Trait("AC", "FEAT-013/US-2/S1")]
    [InlineData(EmailVerificationConfirmResult.Verified, "Verified")]
    [InlineData(EmailVerificationConfirmResult.AlreadyVerified, "AlreadyVerified")]
    public async Task Confirm_Accepted_Returns200WithTheResult(EmailVerificationConfirmResult result, string expected)
    {
        _service.Setup(s => s.ConfirmAsync(Token, It.IsAny<CancellationToken>())).ReturnsAsync(result);

        var response = await Confirm().HandleAsync(new ConfirmEmailVerificationRequest(Token), Ct);

        var ok = response.ShouldBeOfType<Ok<ConfirmEmailVerificationResponse>>();
        ok.StatusCode.ShouldBe(200);
        ok.Value!.Result.ShouldBe(expected);
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-2/S4")]
    public async Task Confirm_MalformedAndUnknownTokens_GetTheSame400Body()
    {
        _service.Setup(s => s.ConfirmAsync(It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync(EmailVerificationConfirmResult.Invalid);

        var malformed = await ExecuteAsync(await Confirm().HandleAsync(new ConfirmEmailVerificationRequest("tampered"), Ct));
        var unknown = await ExecuteAsync(await Confirm().HandleAsync(new ConfirmEmailVerificationRequest(Token), Ct));

        malformed.Status.ShouldBe(400);
        System.Text.RegularExpressions.Regex.Replace(malformed.Body, "\"traceId\":\"[^\"]*\"", string.Empty)
            .ShouldBe(System.Text.RegularExpressions.Regex.Replace(unknown.Body, "\"traceId\":\"[^\"]*\"", string.Empty));
        malformed.Body.ShouldContain("verification-link-invalid");
        malformed.Body.ShouldNotContain("tampered");
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-2/S2")]
    public async Task Confirm_Expired_Is410WithItsOwnType()
    {
        _service.Setup(s => s.ConfirmAsync(Token, It.IsAny<CancellationToken>())).ReturnsAsync(EmailVerificationConfirmResult.Expired);

        var response = await ExecuteAsync(await Confirm().HandleAsync(new ConfirmEmailVerificationRequest(Token), Ct));

        response.Status.ShouldBe(410);
        response.Body.ShouldContain("verification-link-expired");
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-2/S3")]
    public async Task Confirm_UsedOrReplaced_Is410WithItsOwnType()
    {
        _service.Setup(s => s.ConfirmAsync(Token, It.IsAny<CancellationToken>())).ReturnsAsync(EmailVerificationConfirmResult.NoLongerValid);

        var response = await ExecuteAsync(await Confirm().HandleAsync(new ConfirmEmailVerificationRequest(Token), Ct));

        response.Status.ShouldBe(410);
        response.Body.ShouldContain("verification-link-no-longer-valid");
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-2/S1")]
    public async Task Confirm_DatabaseDown_Is503WithRetryAfter_AndNothingElseIsMapped()
    {
        _service.Setup(s => s.ConfirmAsync(Token, It.IsAny<CancellationToken>())).ThrowsAsync(new TimeoutException());

        var response = await Confirm().HandleAsync(new ConfirmEmailVerificationRequest(Token), Ct);

        response.ShouldBeOfType<ProblemWithRetryAfter>().Problem.StatusCode.ShouldBe(503);
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-2/S1")]
    public async Task Confirm_UnexpectedException_Propagates()
    {
        _service.Setup(s => s.ConfirmAsync(Token, It.IsAny<CancellationToken>())).ThrowsAsync(new InvalidOperationException());

        await Should.ThrowAsync<InvalidOperationException>(() => Confirm().HandleAsync(new ConfirmEmailVerificationRequest(Token), Ct));
    }

    // ---- validator ---------------------------------------------------------------------------------------------------------

    [Theory]
    [Trait("AC", "FEAT-013/US-2/S4")]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData(" ", false)]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA", false)]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA", false)]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA+", false)]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=", false)]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA ", false)]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA", true)]
    [InlineData("abcdefghijklmnopqrstuvwxyz0123456789_-ABCDE", true)]
    public void Validator_AcceptsExactly43Base64UrlCharacters(string? token, bool valid)
    {
        var result = new ConfirmEmailVerificationRequestValidator().Validate(new ConfirmEmailVerificationRequest(token));

        result.IsValid.ShouldBe(valid);
        result.Errors.ShouldAllBe(error => error.ErrorMessage.StartsWith("Token ", StringComparison.Ordinal));
    }

    // ---- resend ---------------------------------------------------------------------------------------------------------

    private void IssueReturns(EmailVerificationIssueStatus status, DateTimeOffset? retryAt = null) =>
        _service.Setup(s => s.IssueAsync(TestPrincipals.AnnaId, EmailVerificationOrigin.Resend, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new EmailVerificationIssueResult(status, retryAt));

    [Fact]
    [Trait("AC", "FEAT-013/US-3/S1")]
    public async Task Resend_Sent_Is202()
    {
        IssueReturns(EmailVerificationIssueStatus.Sent);

        var response = await Resend().HandleAsync(TestPrincipals.User(), Ct);

        var accepted = response.ShouldBeOfType<Accepted<ResendEmailVerificationResponse>>();
        accepted.StatusCode.ShouldBe(202);
        accepted.Value!.Result.ShouldBe("Sent");
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-3/S6")]
    public async Task Resend_AlreadyVerified_Is200_WithoutAMail()
    {
        IssueReturns(EmailVerificationIssueStatus.AlreadyVerified);

        var response = await Resend().HandleAsync(TestPrincipals.User(), Ct);

        response.ShouldBeOfType<Ok<ResendEmailVerificationResponse>>().Value!.Result.ShouldBe("AlreadyVerified");
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-3/S2")]
    public async Task Resend_Cooldown_Is429WithRetryAfterSecondsAndRetryAtInUtc()
    {
        var retryAt = _time.GetUtcNow().AddSeconds(30.4);
        IssueReturns(EmailVerificationIssueStatus.Cooldown, retryAt);

        var response = await Resend().HandleAsync(TestPrincipals.User(), Ct);

        var problem = response.ShouldBeOfType<ProblemWithRetryAfter>();
        problem.Problem.StatusCode.ShouldBe(429);
        problem.RetryAfterSeconds.ShouldBe(31);
        var body = await ExecuteAsync(response);
        body.Headers.RetryAfter.ToString().ShouldBe("31");
        body.Body.ShouldContain("verification-resend-cooldown");
        body.Body.ShouldContain("retryAt");
        body.Body.ShouldContain("2026-11-01T12:00:30");
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-3/S3")]
    public async Task Resend_HourlyLimit_Is429WithItsOwnType()
    {
        IssueReturns(EmailVerificationIssueStatus.HourlyLimit, _time.GetUtcNow().AddMinutes(20));

        var response = await Resend().HandleAsync(TestPrincipals.User(), Ct);

        var problem = response.ShouldBeOfType<ProblemWithRetryAfter>();
        problem.Problem.StatusCode.ShouldBe(429);
        problem.RetryAfterSeconds.ShouldBe(1200);
        (await ExecuteAsync(response)).Body.ShouldContain("verification-resend-hourly-limit");
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-3/S3")]
    public async Task Resend_DailyLimit_Is429WithRetryAfter_ReusingTheLimitType()
    {
        IssueReturns(EmailVerificationIssueStatus.DailyLimit, _time.GetUtcNow().AddHours(3));

        var response = await Resend().HandleAsync(TestPrincipals.User(), Ct);

        var problem = response.ShouldBeOfType<ProblemWithRetryAfter>();
        problem.Problem.StatusCode.ShouldBe(429);
        problem.RetryAfterSeconds.ShouldBe(3 * 3600);
        (await ExecuteAsync(response)).Body.ShouldContain("verification-resend-hourly-limit");
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-3/S2")]
    public async Task Resend_RetryTimeInThePast_StillGivesAtLeastOneSecond()
    {
        IssueReturns(EmailVerificationIssueStatus.Cooldown, _time.GetUtcNow().AddSeconds(-5));

        var response = await Resend().HandleAsync(TestPrincipals.User(), Ct);

        response.ShouldBeOfType<ProblemWithRetryAfter>().RetryAfterSeconds.ShouldBe(1);
    }

    [Theory]
    [Trait("AC", "FEAT-013/US-3/S4")]
    [InlineData(EmailVerificationIssueStatus.BudgetExhausted)]
    [InlineData(EmailVerificationIssueStatus.NotSent)]
    public async Task Resend_BudgetOrProviderFailure_Is503WithRetryAfter(EmailVerificationIssueStatus status)
    {
        IssueReturns(status);

        var response = await Resend().HandleAsync(TestPrincipals.User(), Ct);

        var problem = response.ShouldBeOfType<ProblemWithRetryAfter>();
        problem.Problem.StatusCode.ShouldBe(503);
        problem.RetryAfterSeconds.ShouldBe(60);
        (await ExecuteAsync(response)).Body.ShouldContain("verification-email-unavailable");
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-3/S6")]
    public async Task Resend_UnknownOrDeletedUser_IsAChallenge()
    {
        IssueReturns(EmailVerificationIssueStatus.UserNotFound);

        var response = await Resend().HandleAsync(TestPrincipals.User(), Ct);

        response.ShouldBeOfType<ChallengeHttpResult>();
    }

    [Theory]
    [Trait("AC", "FEAT-013/US-3/S6")]
    [InlineData("anonymous")]
    [InlineData("no-sub")]
    public async Task Resend_NoSubject_IsAChallenge_AndTheServiceIsNeverCalled(string kind)
    {
        var principal = kind == "anonymous" ? TestPrincipals.Anonymous() : TestPrincipals.WithoutSubject();

        var response = await Resend().HandleAsync(principal, Ct);

        response.ShouldBeOfType<ChallengeHttpResult>();
        _service.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-3/S6")]
    public async Task Resend_TakesTheAccountFromTheSubjectOnly()
    {
        var other = Guid.NewGuid();
        var principal = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim("sub", TestPrincipals.AnnaId.ToString("D")), new Claim("id", other.ToString("D")), new Claim("userId", other.ToString("D"))],
            "Bearer"));
        IssueReturns(EmailVerificationIssueStatus.Sent);

        await Resend().HandleAsync(principal, Ct);

        _service.Verify(s => s.IssueAsync(TestPrincipals.AnnaId, EmailVerificationOrigin.Resend, It.IsAny<CancellationToken>()), Times.Once);
        _service.Verify(s => s.IssueAsync(other, It.IsAny<EmailVerificationOrigin>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-3/S1")]
    public async Task Resend_DatabaseDown_Is503()
    {
        _service.Setup(s => s.IssueAsync(TestPrincipals.AnnaId, EmailVerificationOrigin.Resend, It.IsAny<CancellationToken>())).ThrowsAsync(new TimeoutException());

        (await Resend().HandleAsync(TestPrincipals.User(), Ct)).ShouldBeOfType<ProblemWithRetryAfter>().Problem.StatusCode.ShouldBe(503);
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-3/S1")]
    public void Resend_HasNoIdParameter()
    {
        typeof(ResendEmailVerificationHandler).GetMethod("HandleAsync")!.GetParameters().Select(p => p.ParameterType)
            .ShouldBe([typeof(ClaimsPrincipal), typeof(CancellationToken)]);
    }
}
