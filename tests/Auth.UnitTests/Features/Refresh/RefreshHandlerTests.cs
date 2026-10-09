using Auth.Api.Features.Login;
using Auth.Api.Features.Refresh;
using Auth.Infrastructure.Identity;
using Auth.Infrastructure.Tokens;
using Auth.UnitTests.TestSupport;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Microsoft.IdentityModel.JsonWebTokens;
using Moq;

namespace Auth.UnitTests.Features.Refresh;

public sealed class RefreshHandlerTests : IDisposable
{
    private const string Presented = "PRESENTED-TOKEN-PLACEHOLDER-0000000000000";
    private const string Successor = "SUCCESSOR-TOKEN-PLACEHOLDER-00000000000000";
    private static readonly Guid _sessionId = Guid.Parse("eeeeeeee-eeee-eeee-eeee-eeeeeeeeeeee");

    private readonly Mock<IRefreshTokenService> _refreshTokens = new(MockBehavior.Strict);
    private readonly ConfigurationSigningKeyProvider _keys = TestSigningKeys.Provider();
    private readonly AuditHarness _audit = new();
    private readonly TestIdentity _identity;
    private readonly RefreshHandler _handler;
    private readonly AppUser _anna;

    public RefreshHandlerTests()
    {
        _identity = TestIdentity.Create(loggerFactory: _audit.LoggerFactory);
        _anna = _identity.AddUserAsync("anna.k@example.com", "Sunny-Meadow-42").GetAwaiter().GetResult();
        _handler = new RefreshHandler(
            _refreshTokens.Object,
            new AccessTokenIssuer(Options.Create(TestSigningKeys.Options()), _keys, new FakeTimeProvider(new DateTimeOffset(2026, 10, 4, 12, 0, 0, TimeSpan.Zero))),
            _identity.UserManager,
            _audit.Audit);
    }

    public void Dispose()
    {
        _identity.Dispose();
        _audit.Dispose();
        _keys.Dispose();
    }

    private void SetupRotation(RefreshResult result) =>
        _refreshTokens.Setup(service => service.RotateAsync(It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync(result);

    private static RefreshResult Success(Guid userId, TimeSpan expiresIn) =>
        RefreshResult.Success(userId, new IssuedRefreshToken(Successor, expiresIn, _sessionId));

    private Task<Results<Ok<TokenResponse>, ProblemHttpResult>> RefreshAsync(string? token = Presented) =>
        _handler.HandleAsync(new RefreshRequest(token), TestContext.Current.CancellationToken);

    [Fact]
    [Trait("AC", "US-8/S1")]
    public async Task Handle_ValidRefreshToken_Returns200WithANewAccessTokenAndTheNewRefreshToken()
    {
        SetupRotation(Success(_anna.Id, TimeSpan.FromDays(10)));

        var result = await RefreshAsync();

        var body = result.Result.ShouldBeOfType<Ok<TokenResponse>>().Value.ShouldNotBeNull();
        body.TokenType.ShouldBe("Bearer");
        body.ExpiresIn.ShouldBe(900);
        body.RefreshToken.ShouldBe(Successor);
        body.RefreshToken.ShouldNotBe(Presented);
        body.RefreshTokenExpiresIn.ShouldBe(10 * 24 * 3600);
        var jwt = new JsonWebToken(body.AccessToken);
        jwt.Subject.ShouldBe(_anna.Id.ToString("D"));
        jwt.Claims.Where(claim => claim.Type == "role").Select(claim => claim.Value).ShouldBe(["User"]);
        _refreshTokens.Verify(service => service.RotateAsync(Presented, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    [Trait("AC", "US-8/S1")]
    public async Task Handle_ValidRefreshToken_RemainingSessionLifetimeShrinksWithEachRotation()
    {
        SetupRotation(Success(_anna.Id, TimeSpan.FromDays(7).Add(TimeSpan.FromSeconds(0.5))));

        var body = (await RefreshAsync()).Result.ShouldBeOfType<Ok<TokenResponse>>().Value.ShouldNotBeNull();

        body.RefreshTokenExpiresIn.ShouldBe(7 * 24 * 3600);
    }

    [Theory]
    [InlineData(RefreshRejectionReason.Malformed)]
    [InlineData(RefreshRejectionReason.NotFound)]
    [InlineData(RefreshRejectionReason.RevokedOrExpired)]
    [InlineData(RefreshRejectionReason.ReuseDetected)]
    [InlineData(RefreshRejectionReason.Indeterminate)]
    [InlineData(RefreshRejectionReason.SecurityStampChanged)]
    [InlineData(RefreshRejectionReason.UserNotFound)]
    [Trait("AC", "US-8/S3")]
    [Trait("AC", "FEAT-003/US-3/S2")]
    public async Task Handle_AnyRejection_Returns401WithTheSameStaticProblem(RefreshRejectionReason reason)
    {
        SetupRotation(RefreshResult.Rejected(reason));

        var problem = (await RefreshAsync()).Result.ShouldBeOfType<ProblemHttpResult>();

        problem.StatusCode.ShouldBe(401);
        problem.ProblemDetails.Title.ShouldBe("Unauthorized");
        problem.ProblemDetails.Detail.ShouldBe("Invalid refresh token.");
        problem.ProblemDetails.Type.ShouldBe(Problems401Type);
    }

    private const string Problems401Type = "https://tools.ietf.org/html/rfc9110#section-15.5.2";

    [Fact]
    [Trait("AC", "US-8/S3")]
    public async Task Handle_RejectionReasons_AreOnlyInTheAuditLog()
    {
        SetupRotation(RefreshResult.Rejected(RefreshRejectionReason.RevokedOrExpired));

        await RefreshAsync();

        var record = _audit.AuditRecords.ShouldHaveSingleItem();
        record.Id.Id.ShouldBe(1202);
        record.Message.ShouldContain("RevokedOrExpired");
        record.Message.ShouldNotContain(Presented);
    }

    [Theory]
    [InlineData(RefreshRejectionReason.SecurityStampChanged)]
    [InlineData(RefreshRejectionReason.UserNotFound)]
    [Trait("AC", "FEAT-003/US-3/S2")]
    public async Task Handle_StampOrUserRejection_IsAuditedAs1202WithTheReasonAndOnlyThere(RefreshRejectionReason reason)
    {
        SetupRotation(RefreshResult.Rejected(reason));

        var problem = (await RefreshAsync()).Result.ShouldBeOfType<ProblemHttpResult>();

        problem.ProblemDetails.Detail.ShouldBe("Invalid refresh token.");
        problem.ProblemDetails.Detail.ShouldNotBeNull().ShouldNotContain(reason.ToString());
        var record = _audit.AuditRecords.ShouldHaveSingleItem();
        record.Id.Id.ShouldBe(1202);
        record.Message.ShouldContain($"Reason={reason}");
        record.Message.ShouldNotContain(Presented);
    }

    [Fact]
    [Trait("AC", "US-8/S3")]
    public async Task Handle_ReuseDetected_WritesNoSecondLogEntryBecauseTheServiceAlreadyLoggedTheReuse()
    {
        SetupRotation(RefreshResult.Rejected(RefreshRejectionReason.ReuseDetected));
        using var rejections = _audit.Collect("auth.refresh");

        (await RefreshAsync()).Result.ShouldBeOfType<ProblemHttpResult>().StatusCode.ShouldBe(401);

        _audit.AuditRecords.ShouldBeEmpty();
        rejections.GetMeasurementSnapshot().ShouldHaveSingleItem().Tags["result"].ShouldBe("rejected");
    }

    [Fact]
    [Trait("AC", "US-8/S5")]
    public async Task Handle_EmptyOrMissingToken_Returns401()
    {
        SetupRotation(RefreshResult.Rejected(RefreshRejectionReason.Malformed));

        (await RefreshAsync("")).Result.ShouldBeOfType<ProblemHttpResult>().StatusCode.ShouldBe(401);
        (await RefreshAsync(null)).Result.ShouldBeOfType<ProblemHttpResult>().StatusCode.ShouldBe(401);
        (await _handler.HandleAsync(null, TestContext.Current.CancellationToken)).Result.ShouldBeOfType<ProblemHttpResult>().StatusCode.ShouldBe(401);
        _refreshTokens.Verify(service => service.RotateAsync(null, It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    [Fact]
    [Trait("AC", "US-8/S3")]
    public async Task Handle_SessionOwnerDoesNotExistAnymore_Returns401()
    {
        SetupRotation(Success(Guid.NewGuid(), TimeSpan.FromDays(1)));

        var result = await RefreshAsync();

        result.Result.ShouldBeOfType<ProblemHttpResult>().StatusCode.ShouldBe(401);
        _audit.AuditRecords.ShouldHaveSingleItem().Message.ShouldContain("UserNotFound");
    }

    [Fact]
    [Trait("AC", "US-8/S1")]
    public async Task Handle_Success_WritesTheRefreshAuditEventWithoutTokens()
    {
        SetupRotation(Success(_anna.Id, TimeSpan.FromDays(3)));

        var body = (await RefreshAsync()).Result.ShouldBeOfType<Ok<TokenResponse>>().Value.ShouldNotBeNull();

        var record = _audit.AuditRecords.ShouldHaveSingleItem();
        record.Id.Id.ShouldBe(1201);
        record.Message.ShouldContain(_sessionId.ToString());
        record.Message.ShouldNotContain(body.AccessToken);
        record.Message.ShouldNotContain(Presented);
        record.Message.ShouldNotContain(Successor);
    }
}
