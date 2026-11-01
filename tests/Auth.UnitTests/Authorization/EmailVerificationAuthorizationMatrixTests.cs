using Auth.Api.Features.EmailVerification;
using Auth.Infrastructure.EmailVerification;
using Auth.UnitTests.TestSupport;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace Auth.UnitTests.Authorization;

/// <summary>
/// The authorization matrix of the resend handler (FEAT-013 T10): anonymous gets a challenge, every signed-in role acts on its own account only,
/// and no input can name another user. The policy registration of the endpoint is asserted in <c>EmailVerificationEndpointMetadataTests</c>.
/// </summary>
public sealed class EmailVerificationAuthorizationMatrixTests
{
    private readonly Mock<IEmailVerificationService> _service = new(MockBehavior.Strict);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private ResendEmailVerificationHandler Resend() =>
        new(_service.Object, new FakeTimeProvider(DateTimeOffset.UnixEpoch), new FakeLogger<ResendEmailVerificationHandler>());

    [Fact]
    [Trait("AC", "FEAT-013/US-3/S6")]
    public async Task Anonymous_IsChallenged_AndNothingIsIssued()
    {
        var result = await Resend().HandleAsync(TestPrincipals.Anonymous(), Ct);

        result.ShouldBeOfType<ChallengeHttpResult>();
        _service.VerifyNoOtherCalls();
    }

    [Theory]
    [Trait("AC", "FEAT-013/US-3/S6")]
    [InlineData("user")]
    [InlineData("moderator")]
    [InlineData("admin")]
    public async Task EveryRole_ActsOnItsOwnAccountOnly(string role)
    {
        var principal = role switch
        {
            "moderator" => TestPrincipals.Moderator(),
            "admin" => TestPrincipals.Admin(),
            _ => TestPrincipals.User(),
        };
        var ownId = Guid.Parse(principal.FindFirst("sub")!.Value);
        _service.Setup(s => s.IssueAsync(ownId, EmailVerificationOrigin.Resend, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new EmailVerificationIssueResult(EmailVerificationIssueStatus.Sent));

        var result = await Resend().HandleAsync(principal, Ct);

        result.ShouldBeOfType<Accepted<ResendEmailVerificationResponse>>();
        _service.Verify(s => s.IssueAsync(It.Is<Guid>(id => id != ownId), It.IsAny<EmailVerificationOrigin>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-3/S6")]
    public async Task AnotherUsersIdentity_CannotBeAddressed_TheOtherUserIsNeverTouched()
    {
        _service.Setup(s => s.IssueAsync(TestPrincipals.AnnaId, EmailVerificationOrigin.Resend, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new EmailVerificationIssueResult(EmailVerificationIssueStatus.AlreadyVerified));

        await Resend().HandleAsync(TestPrincipals.User(), Ct);

        _service.Verify(s => s.IssueAsync(TestPrincipals.BenId, It.IsAny<EmailVerificationOrigin>(), It.IsAny<CancellationToken>()), Times.Never);
        typeof(ResendEmailVerificationHandler).GetMethod("HandleAsync")!.GetParameters().Length.ShouldBe(2, "the principal and the cancellation token: there is no id parameter");
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-2/S1")]
    public async Task Confirm_NeedsNoSignIn_TheTokenInTheBodyIsTheOnlyInput()
    {
        _service.Setup(s => s.ConfirmAsync("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA", It.IsAny<CancellationToken>())).ReturnsAsync(EmailVerificationConfirmResult.Verified);
        var handler = new ConfirmEmailVerificationHandler(_service.Object, new FakeLogger<ConfirmEmailVerificationHandler>());

        var result = await handler.HandleAsync(new ConfirmEmailVerificationRequest("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA"), Ct);

        result.ShouldBeOfType<Ok<ConfirmEmailVerificationResponse>>();
        typeof(ConfirmEmailVerificationHandler).GetMethod("HandleAsync")!.GetParameters().Select(p => p.ParameterType)
            .ShouldBe([typeof(ConfirmEmailVerificationRequest), typeof(CancellationToken)], "no principal, no header, no query value is read");
    }
}
