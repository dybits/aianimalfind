using System.Text.Json;
using Auth.Api.Features.Login;
using Auth.Infrastructure.Audit;
using Auth.Infrastructure.Identity;
using Auth.Infrastructure.Tokens;
using Auth.UnitTests.TestSupport;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.JsonWebTokens;
using Moq;

namespace Auth.UnitTests.Features.Login;

public sealed class LoginHandlerTests : IDisposable
{
    private const string Email = "anna.k@example.com";
    private const string Password = "Sunny-Meadow-42";

    private readonly LoginFixture _fixture = new();

    public LoginHandlerTests()
    {
        _fixture.Identity.AddUserAsync(Email, Password).GetAwaiter().GetResult();
    }

    public void Dispose() => _fixture.Dispose();

    private static ProblemHttpResult AsProblem(Results<Ok<TokenResponse>, ProblemHttpResult> result) =>
        result.Result.ShouldBeOfType<ProblemHttpResult>();

    [Fact]
    [Trait("AC", "US-5/S1")]
    public async Task Handle_CorrectCredentials_Returns200WithBearerTokenAndFifteenMinuteExpiry()
    {
        _fixture.AllowSessionCreation();

        var result = await _fixture.LoginAsync(Email, Password);

        var ok = result.Result.ShouldBeOfType<Ok<TokenResponse>>();
        ok.StatusCode.ShouldBe(200);
        var body = ok.Value.ShouldNotBeNull();
        body.TokenType.ShouldBe("Bearer");
        body.ExpiresIn.ShouldBe(900);
        body.AccessToken.ShouldNotBeNullOrEmpty();
        body.RefreshToken.ShouldBe(LoginFixture.RefreshTokenValue);
        body.RefreshTokenExpiresIn.ShouldBe(14 * 24 * 3600);
    }

    [Fact]
    [Trait("AC", "US-5/S1")]
    public async Task Handle_CorrectCredentials_AccessTokenCarriesUserIdEmailRoleIssuerAudienceAndExpiry()
    {
        _fixture.AllowSessionCreation();
        var userId = _fixture.Identity.Store.Users.Single().Id;

        var body = (await _fixture.LoginAsync(Email, Password)).Result.ShouldBeOfType<Ok<TokenResponse>>().Value.ShouldNotBeNull();

        var jwt = new JsonWebToken(body.AccessToken);
        jwt.Subject.ShouldBe(userId.ToString("D"));
        jwt.GetPayloadValue<string>("email").ShouldBe(Email);
        jwt.Claims.Where(claim => claim.Type == "role").Select(claim => claim.Value).ShouldBe(["User"]);
        jwt.Issuer.ShouldBe(TestSigningKeys.Issuer);
        jwt.Audiences.ShouldBe(["aianimalfind-api"]);
        new DateTimeOffset(jwt.IssuedAt).ShouldBe(_fixture.StartedAt);
        new DateTimeOffset(jwt.ValidTo).ShouldBe(_fixture.StartedAt.AddMinutes(15));
    }

    [Fact]
    [Trait("AC", "US-9/S2")]
    public async Task Handle_CorrectCredentials_AccessTokenContainsExactlyTheRolesOfTheAccount()
    {
        _fixture.AllowSessionCreation();
        await _fixture.Identity.AddUserAsync("mo@example.com", Password, RoleNames.Moderator);

        var body = (await _fixture.LoginAsync("mo@example.com", Password)).Result.ShouldBeOfType<Ok<TokenResponse>>().Value.ShouldNotBeNull();

        new JsonWebToken(body.AccessToken).Claims.Where(claim => claim.Type == "role").Select(claim => claim.Value).ShouldBe(["Moderator"]);
    }

    [Fact]
    [Trait("AC", "US-5/S1")]
    public async Task Handle_CorrectCredentials_ResponseHasSnakeCaseMembersAndNoPasswordData()
    {
        _fixture.AllowSessionCreation();

        var body = (await _fixture.LoginAsync(Email, Password)).Result.ShouldBeOfType<Ok<TokenResponse>>().Value.ShouldNotBeNull();

        using var json = JsonDocument.Parse(JsonSerializer.Serialize(body, JsonSerializerOptions.Web));
        json.RootElement.EnumerateObject().Select(property => property.Name).ShouldBe(
            ["access_token", "token_type", "expires_in", "refresh_token", "refresh_token_expires_in"], ignoreOrder: true);
        JsonSerializer.Serialize(body, JsonSerializerOptions.Web).ShouldNotContain(Password);
    }


    [Fact]
    [Trait("AC", "US-5/S1")]
    public async Task Handle_FullWidthSpellingOfTheEmail_LogsInToTheSameAccountAsTheNormalisedOne()
    {
        _fixture.AllowSessionCreation();
        var userId = _fixture.Identity.Store.Users.Single().Id;

        var body = (await _fixture.LoginAsync("\uFF21NNA.K@\uFF25xample.com", Password)).Result.ShouldBeOfType<Ok<TokenResponse>>().Value.ShouldNotBeNull();

        new JsonWebToken(body.AccessToken).Subject.ShouldBe(userId.ToString("D"));
    }
    [Fact]
    [Trait("AC", "US-5/S1")]
    public async Task Handle_EmailInAnotherCase_StillLogsIn()
    {
        _fixture.AllowSessionCreation();

        var result = await _fixture.LoginAsync("  ANNA.K@Example.com ", Password);

        result.Result.ShouldBeOfType<Ok<TokenResponse>>();
    }

    [Fact]
    [Trait("AC", "US-5/S1")]
    public async Task Handle_CorrectCredentials_StartsExactlyOneRefreshSessionForTheUser()
    {
        _fixture.AllowSessionCreation();
        var userId = _fixture.Identity.Store.Users.Single().Id;

        await _fixture.LoginAsync(Email, Password);

        _fixture.RefreshTokens.Verify(service => service.IssueForNewSessionAsync(userId, It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-12/S3")]
    public async Task Handle_CorrectCredentials_BindsTheSessionToTheSecurityStampLoadedBeforeThePasswordCheck()
    {
        _fixture.AllowSessionCreation();
        var user = _fixture.Identity.Store.Users.Single();
        var stampAtLogin = user.SecurityStamp.ShouldNotBeNull();

        await _fixture.LoginAsync(Email, Password);

        _fixture.RefreshTokens.Verify(service => service.IssueForNewSessionAsync(user.Id, stampAtLogin, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-12/S3")]
    public async Task Handle_StampChangesAfterTheAccountWasLoaded_TheSessionCarriesTheStampThatWasLoaded()
    {
        // A Google link that commits after the account was loaded changes the stamp; the session must keep the old one so
        // that its first rotation is rejected (the racing login of ADR-0010).
        using var racing = new LoginFixture(gate: identity => new StampChangingGate(identity.Attempts, identity.Store));
        await racing.Identity.AddUserAsync(Email, Password);
        racing.AllowSessionCreation();
        var stampAtLoad = racing.Identity.Store.Users.Single().SecurityStamp.ShouldNotBeNull();

        await racing.LoginAsync(Email, Password);

        var boundTo = racing.RefreshTokens.Invocations
            .Single(invocation => invocation.Method.Name == nameof(IRefreshTokenService.IssueForNewSessionAsync))
            .Arguments[1];
        boundTo.ShouldBe(stampAtLoad);
        boundTo.ShouldNotBe(StampChangingGate.StampAfterTheLink);
        racing.Identity.Store.Users.Single().SecurityStamp.ShouldBe(StampChangingGate.StampAfterTheLink);
    }

    /// <summary>Changes the stored stamp when the attempt is reserved: the moment after the account was loaded.</summary>
    private sealed class StampChangingGate(ILoginAttemptGate inner, InMemoryUserStore store) : ILoginAttemptGate
    {
        public const string StampAfterTheLink = "stamp-after-the-google-link";

        public Task<AttemptReservation> TryReserveAsync(Guid userId, DateTimeOffset now, CancellationToken cancellationToken)
        {
            store.Users.Single().SecurityStamp = StampAfterTheLink;
            return inner.TryReserveAsync(userId, now, cancellationToken);
        }

        public Task<bool> TryClearAsync(AttemptReservation reservation, DateTimeOffset now, CancellationToken cancellationToken) =>
            inner.TryClearAsync(reservation, now, cancellationToken);
    }


    [Fact]
    [Trait("AC", "US-5/S2")]
    public async Task Handle_WrongPassword_Returns401WithTheGenericDetail()
    {
        var problem = AsProblem(await _fixture.LoginAsync(Email, "Not-The-Password-1"));

        problem.StatusCode.ShouldBe(401);
        problem.ProblemDetails.Detail.ShouldBe("Invalid email or password.");
        problem.ProblemDetails.Title.ShouldBe("Unauthorized");
    }

    [Fact]
    [Trait("AC", "US-5/S3")]
    public async Task Handle_UnknownEmailWrongPasswordAndLockedAccount_GiveIdenticalResponses()
    {
        await _fixture.Identity.AddUserAsync("locked@example.com", Password);
        for (var attempt = 0; attempt < 5; attempt++)
        {
            await _fixture.LoginAsync("locked@example.com", "Not-The-Password-1");
        }

        var unknown = AsProblem(await _fixture.LoginAsync("nobody@example.com", "Not-The-Password-1"));
        var wrong = AsProblem(await _fixture.LoginAsync(Email, "Not-The-Password-1"));
        var locked = AsProblem(await _fixture.LoginAsync("locked@example.com", Password));

        string Describe(ProblemHttpResult problem) => JsonSerializer.Serialize(problem.ProblemDetails, JsonSerializerOptions.Web)
            + problem.StatusCode + problem.ContentType;

        Describe(wrong).ShouldBe(Describe(unknown));
        Describe(locked).ShouldBe(Describe(unknown));
    }

    [Fact]
    [Trait("AC", "US-5/S2")]
    public async Task Handle_FailedLogin_NeverStartsARefreshSession()
    {
        await _fixture.LoginAsync(Email, "Not-The-Password-1");
        await _fixture.LoginAsync("nobody@example.com", Password);

        _fixture.RefreshTokens.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "US-9/S2")]
    public async Task Handle_LoginRequestWithARoleField_DoesNotChangeTheRoles()
    {
        _fixture.AllowSessionCreation();
        var request = JsonSerializer.Deserialize<LoginRequest>(
            """{"email":"anna.k@example.com","password":"Sunny-Meadow-42","role":"Admin"}""", JsonSerializerOptions.Web).ShouldNotBeNull();

        var body = (await _fixture.Handler.HandleAsync(request, TestContext.Current.CancellationToken)).Result
            .ShouldBeOfType<Ok<TokenResponse>>().Value.ShouldNotBeNull();

        new JsonWebToken(body.AccessToken).Claims.Where(claim => claim.Type == "role").Select(claim => claim.Value).ShouldBe(["User"]);
        _fixture.Identity.Store.RolesOf(_fixture.Identity.Store.Users.Single().Id).ShouldBe(["User"]);
    }

    [Fact]
    [Trait("AC", "US-5/S6")]
    public async Task Handle_SuccessAndFailure_AuditEventsCarryMaskedEmailAndNeitherPasswordNorToken()
    {
        _fixture.AllowSessionCreation();

        var success = (await _fixture.LoginAsync(Email, Password)).Result.ShouldBeOfType<Ok<TokenResponse>>().Value.ShouldNotBeNull();
        await _fixture.LoginAsync(Email, "Not-The-Password-1");

        var records = _fixture.Audit.AuditRecords;
        records.Select(record => record.Id.Id).ShouldBe([1101, 1102]);
        foreach (var record in records)
        {
            record.Message.ShouldContain("a***@example.com");
            record.Message.ShouldNotContain(Email);
            record.Message.ShouldNotContain(Password);
            record.Message.ShouldNotContain("Not-The-Password-1");
            record.Message.ShouldNotContain(success.AccessToken);
            record.Message.ShouldNotContain(success.RefreshToken);
        }
    }

    [Fact]
    [Trait("AC", "BR-11")]
    public async Task Handle_FailureReasons_AreOnlyInTheAuditLog()
    {
        await _fixture.LoginAsync("nobody@example.com", Password);
        await _fixture.LoginAsync(Email, "Not-The-Password-1");

        var records = _fixture.Audit.AuditRecords;
        records[0].Message.ShouldContain(nameof(LoginFailureReason.UnknownEmail));
        records[1].Message.ShouldContain(nameof(LoginFailureReason.WrongPassword));
        records.ShouldAllBe(record => record.Level == LogLevel.Warning);
    }
}
