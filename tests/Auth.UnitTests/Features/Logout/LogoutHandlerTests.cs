using Auth.Api.Features.Logout;
using Auth.Infrastructure.Tokens;
using Auth.UnitTests.TestSupport;
using Microsoft.AspNetCore.Http.HttpResults;
using Moq;

namespace Auth.UnitTests.Features.Logout;

public sealed class LogoutHandlerTests
{
    private const string Token = "SOME-REFRESH-TOKEN-PLACEHOLDER-0000000000000";

    private readonly Mock<IRefreshTokenService> _refreshTokens = new(MockBehavior.Strict);
    private readonly LogoutHandler _handler;

    public LogoutHandlerTests()
    {
        _handler = new LogoutHandler(_refreshTokens.Object);
    }

    private void SetupRevoke(bool revoked) =>
        _refreshTokens
            .Setup(service => service.RevokeAsync(It.IsAny<string?>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(revoked);

    [Fact]
    [Trait("AC", "US-8/S4")]
    public async Task Handle_OwnToken_RevokesItForTheCallerAndReturns204()
    {
        SetupRevoke(true);

        var result = await _handler.HandleAsync(new LogoutRequest(Token), TestPrincipals.User(), TestContext.Current.CancellationToken);

        result.StatusCode.ShouldBe(204);
        _refreshTokens.Verify(service => service.RevokeAsync(Token, TestPrincipals.AnnaId, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    [Trait("AC", "US-8/S5")]
    public async Task Handle_UnknownOrForeignToken_StillReturns204WithoutRevealingAnything()
    {
        SetupRevoke(false);

        var result = await _handler.HandleAsync(new LogoutRequest(Token), TestPrincipals.User(), TestContext.Current.CancellationToken);

        result.ShouldBeOfType<NoContent>().StatusCode.ShouldBe(204);
    }

    [Fact]
    [Trait("AC", "US-8/S5")]
    public async Task Handle_TokenOfAnotherUser_IsPassedWithTheCallersIdSoItCannotBeRevoked()
    {
        SetupRevoke(false);

        await _handler.HandleAsync(new LogoutRequest(Token), TestPrincipals.OtherUser(), TestContext.Current.CancellationToken);

        _refreshTokens.Verify(service => service.RevokeAsync(Token, TestPrincipals.BenId, It.IsAny<CancellationToken>()), Times.Once);
        _refreshTokens.Verify(service => service.RevokeAsync(It.IsAny<string?>(), TestPrincipals.AnnaId, It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [Trait("AC", "US-8/S5")]
    public async Task Handle_EmptyToken_Returns204(string? token)
    {
        SetupRevoke(false);

        (await _handler.HandleAsync(new LogoutRequest(token), TestPrincipals.User(), TestContext.Current.CancellationToken)).StatusCode.ShouldBe(204);
    }

    [Fact]
    [Trait("AC", "US-8/S5")]
    public async Task Handle_NoBody_Returns204()
    {
        SetupRevoke(false);

        (await _handler.HandleAsync(null, TestPrincipals.User(), TestContext.Current.CancellationToken)).StatusCode.ShouldBe(204);
    }

    [Fact]
    [Trait("AC", "US-8/S6")]
    public async Task Handle_PrincipalWithoutASubject_RevokesNothing()
    {
        var result = await _handler.HandleAsync(new LogoutRequest(Token), TestPrincipals.WithoutSubject(), TestContext.Current.CancellationToken);

        result.StatusCode.ShouldBe(204);
        _refreshTokens.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "US-8/S6")]
    public async Task Handle_AnonymousPrincipal_RevokesNothing()
    {
        await _handler.HandleAsync(new LogoutRequest(Token), TestPrincipals.Anonymous(), TestContext.Current.CancellationToken);

        _refreshTokens.VerifyNoOtherCalls();
    }
}
