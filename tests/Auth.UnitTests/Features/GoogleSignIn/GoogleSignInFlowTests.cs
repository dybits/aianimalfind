using System.Security.Claims;
using System.Text.Json;
using Auth.Api.Features.CurrentUser;
using Auth.Api.Features.GoogleSignIn;
using Auth.Api.Features.Login;
using Auth.Api.Features.Logout;
using Auth.Api.Hosting;
using Auth.Infrastructure.Identity;
using Auth.Infrastructure.Tokens;
using Auth.UnitTests.TestSupport;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.IdentityModel.JsonWebTokens;

namespace Auth.UnitTests.Features.GoogleSignIn;

/// <summary>
/// Google sign-in end to end through the real validator (with locally signed fake tokens), account service, refresh service
/// and handlers over the in-memory database. Only Google and the database are replaced; the rules are the production ones.
/// </summary>
public sealed class GoogleSignInFlowTests : IDisposable
{
    private const string Email = TestGoogleTokens.Email;
    private const string Password = "Sunny-Meadow-42";
    private const string OtherVerifier = "b3RoZXItdmVyaWZpZXItMDAwMDAwMDAwMDAwMDAwMDAwMDA";

    private readonly AuthFlowFixture _flow = new();

    public void Dispose() => _flow.Dispose();

    private AppUser OnlyUser => _flow.Identity.Store.Users.Single();

    private static IEnumerable<string> RolesOf(TokenResponse tokens) =>
        new JsonWebToken(tokens.AccessToken).Claims.Where(claim => claim.Type == "role").Select(claim => claim.Value);

    private static ClaimsPrincipal PrincipalOf(TokenResponse tokens) =>
        TestPrincipals.Authenticated(Guid.Parse(new JsonWebToken(tokens.AccessToken).Subject), Email, RoleNames.User);

    private string FreshToken(string verifier = OtherVerifier) => _flow.GoogleToken().WithNonceFor(verifier).Build();

    // ---- new and returning users ----

    [Fact]
    [Trait("AC", "FEAT-003/US-1/S1")]
    public async Task FirstTimeGoogleUser_GetsATokenPairWithTheRoleUserOnlyAndAPasswordlessAccountLinkedToGoogle()
    {
        var tokens = await _flow.GoogleSignInAsync();

        tokens.TokenType.ShouldBe("Bearer");
        tokens.ExpiresIn.ShouldBe(900);
        tokens.RefreshToken.ShouldNotBeNullOrEmpty();
        var jwt = new JsonWebToken(tokens.AccessToken);
        jwt.Subject.ShouldBe(OnlyUser.Id.ToString("D"));
        jwt.GetPayloadValue<string>("email").ShouldBe(Email);
        RolesOf(tokens).ShouldBe(["User"]);
        OnlyUser.PasswordHash.ShouldBeNull();
        OnlyUser.EmailConfirmed.ShouldBeTrue();
        _flow.Identity.Store.LoginsOf(OnlyUser.Id).ShouldBe([("Google", TestGoogleTokens.Subject)]);
        _flow.Audit.AuditRecords.ShouldHaveSingleItem().Id.Id.ShouldBe(1402);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-1/S2")]
    public async Task ReturningGoogleUser_GetsANewPairForTheSameUserIdAndNoSecondAccount()
    {
        var first = await _flow.GoogleSignInAsync();

        var second = await _flow.GoogleSignInAsync(FreshToken(), OtherVerifier);

        new JsonWebToken(second.AccessToken).Subject.ShouldBe(new JsonWebToken(first.AccessToken).Subject);
        second.RefreshToken.ShouldNotBe(first.RefreshToken);
        _flow.Identity.Store.Users.ShouldHaveSingleItem();
        _flow.Audit.AuditRecords.Select(record => record.Id.Id).ShouldBe([1402, 1401]);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-1/S3")]
    public async Task ReturningUser_WhoseGoogleEmailChanged_SignsInToTheSameAccountAndTheStoredEmailIsNotChanged()
    {
        await _flow.GoogleSignInAsync();

        var changedEmail = _flow.GoogleToken().WithNonceFor(OtherVerifier).WithEmail("anna.new@gmail.com").Build();

        var second = await _flow.GoogleSignInAsync(changedEmail, OtherVerifier);

        new JsonWebToken(second.AccessToken).Subject.ShouldBe(OnlyUser.Id.ToString("D"));
        new JsonWebToken(second.AccessToken).GetPayloadValue<string>("email").ShouldBe(Email);
        OnlyUser.Email.ShouldBe(Email);
        _flow.Identity.Store.Users.ShouldHaveSingleItem();
        _flow.Audit.AuditRecords[^1].Message.ShouldContain("EmailMatches=False");
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-1/S4")]
    public async Task GoogleSession_BehavesLikeAPasswordSession_RefreshMeAndLogout()
    {
        var google = await _flow.GoogleSignInAsync();

        var refreshed = await _flow.RefreshAsync(google.RefreshToken);
        var me = (await _flow.Me.HandleAsync(PrincipalOf(refreshed), TestContext.Current.CancellationToken)).Result
            .ShouldBeOfType<Ok<MeResponse>>().Value.ShouldNotBeNull();
        var logout = await _flow.Logout.HandleAsync(new LogoutRequest(refreshed.RefreshToken), PrincipalOf(refreshed), TestContext.Current.CancellationToken);

        me.Email.ShouldBe(Email);
        me.Roles.ShouldBe(["User"]);
        logout.StatusCode.ShouldBe(204);
        (await _flow.RefreshStatusAsync(refreshed.RefreshToken)).ShouldBe(401);
        // Reuse detection works as for a password login.
        (await _flow.RefreshStatusAsync(google.RefreshToken)).ShouldBe(401);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-1/S4")]
    public async Task GoogleSession_ExpiresAfterFourteenDaysLikeAnyOther()
    {
        var google = await _flow.GoogleSignInAsync();

        _flow.Time.Advance(TimeSpan.FromDays(14) + TimeSpan.FromSeconds(1));

        (await _flow.RefreshStatusAsync(google.RefreshToken)).ShouldBe(401);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-1/S5")]
    public async Task TwoValidSignInsForTheSameNewGoogleAccount_EndWithOneAccountAndTwoTokenPairs()
    {
        var first = await _flow.GoogleSignInAsync();
        var second = await _flow.GoogleSignInAsync(FreshToken(), OtherVerifier);

        _flow.Identity.Store.Users.ShouldHaveSingleItem();
        new JsonWebToken(second.AccessToken).Subject.ShouldBe(new JsonWebToken(first.AccessToken).Subject);
        _flow.Sessions.Sessions.Count(session => session.RevokedAt is null).ShouldBe(2);
    }

    // ---- passwords and Google ----

    [Fact]
    [Trait("AC", "FEAT-003/US-1/S6")]
    public async Task RegisteringTheEmailOfAGoogleCreatedAccount_Is409()
    {
        await _flow.GoogleSignInAsync();

        var result = await _flow.Register.HandleAsync(new Auth.Api.Features.Register.RegisterRequest(Email, Password), TestContext.Current.CancellationToken);

        result.Result.ShouldBeOfType<ProblemHttpResult>().StatusCode.ShouldBe(409);
        _flow.Identity.Store.Users.ShouldHaveSingleItem().PasswordHash.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-1/S7")]
    public async Task PasswordLoginOfAGoogleOnlyAccount_IsTheGenericInvalidEmailOrPassword401()
    {
        await _flow.GoogleSignInAsync();

        var result = await _flow.Login.HandleAsync(new LoginRequest(Email, Password), TestContext.Current.CancellationToken);
        var unknown = await _flow.Login.HandleAsync(new LoginRequest("nobody@gmail.com", Password), TestContext.Current.CancellationToken);

        var problem = result.Result.ShouldBeOfType<ProblemHttpResult>();
        problem.StatusCode.ShouldBe(401);
        problem.ProblemDetails.Detail.ShouldBe("Invalid email or password.");
        problem.ProblemDetails.Detail.ShouldBe(unknown.Result.ShouldBeOfType<ProblemHttpResult>().ProblemDetails.Detail);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-1/S8")]
    public async Task PasswordLockout_DoesNotBlockGoogleSignIn_AndTheLinkClearsTheLock()
    {
        await _flow.RegisterAsync(Email);
        for (var attempt = 0; attempt < 5; attempt++)
        {
            await _flow.Login.HandleAsync(new LoginRequest(Email, "Not-The-Password-1"), TestContext.Current.CancellationToken);
        }

        OnlyUser.LockoutEnd.ShouldNotBeNull();

        var tokens = await _flow.GoogleSignInAsync();

        new JsonWebToken(tokens.AccessToken).Subject.ShouldBe(OnlyUser.Id.ToString("D"));
        OnlyUser.LockoutEnd.ShouldBeNull();
        OnlyUser.AccessFailedCount.ShouldBe(0);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-1/S8")]
    public async Task PasswordLockedGoogleAccount_StillSignsInWithGoogle()
    {
        await _flow.GoogleSignInAsync();
        OnlyUser.LockoutEnd = DateTimeOffset.UtcNow.AddMinutes(10);
        OnlyUser.AccessFailedCount = 5;

        (await _flow.GoogleSignInStatusAsync(FreshToken(), OtherVerifier)).ShouldBe(200);
    }

    // ---- linking (D2) ----

    [Fact]
    [Trait("AC", "FEAT-003/US-3/S1")]
    [Trait("AC", "FEAT-003/US-3/S2")]
    public async Task GoogleSignInOfAPasswordAccount_LinksItRemovesThePasswordAndRevokesTheOldSessions()
    {
        await _flow.RegisterAsync(Email);
        var passwordLogin = await _flow.LoginAsync(Email);
        var userId = OnlyUser.Id;

        var google = await _flow.GoogleSignInAsync();

        new JsonWebToken(google.AccessToken).Subject.ShouldBe(userId.ToString("D"));
        _flow.Identity.Store.Users.ShouldHaveSingleItem().Id.ShouldBe(userId);
        OnlyUser.PasswordHash.ShouldBeNull();
        _flow.Identity.Store.LoginsOf(userId).ShouldBe([("Google", TestGoogleTokens.Subject)]);
        (await _flow.RefreshStatusAsync(passwordLogin.RefreshToken)).ShouldBe(401);
        var password = await _flow.Login.HandleAsync(new LoginRequest(Email, Password), TestContext.Current.CancellationToken);
        password.Result.ShouldBeOfType<ProblemHttpResult>().ProblemDetails.Detail.ShouldBe("Invalid email or password.");
        var record = _flow.Audit.AuditRecords.Single(entry => entry.Id.Id == 1403);
        record.Message.ShouldContain("PasswordRemoved=True");
        record.Message.ShouldContain("SessionsRevoked=1");
        // The session issued by the Google sign-in itself works.
        (await _flow.RefreshStatusAsync(google.RefreshToken)).ShouldBe(200);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-3/S2")]
    public async Task PreHijack_AttackerRegisteredTheEmailAndHoldsASession_LosesBothWhenTheRealOwnerSignsInWithGoogle()
    {
        await _flow.RegisterAsync(Email, "Attacker-Pass-1");
        var attacker = await _flow.LoginAsync(Email, "Attacker-Pass-1");

        await _flow.GoogleSignInAsync();

        (await _flow.RefreshStatusAsync(attacker.RefreshToken)).ShouldBe(401);
        var password = await _flow.Login.HandleAsync(new LoginRequest(Email, "Attacker-Pass-1"), TestContext.Current.CancellationToken);
        password.Result.ShouldBeOfType<ProblemHttpResult>().StatusCode.ShouldBe(401);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-3/S2")]
    public async Task RacingLogin_SessionCreatedWithTheStampBeforeTheLink_CannotBeRefreshed()
    {
        await _flow.RegisterAsync(Email);
        var stampBeforeTheLink = OnlyUser.SecurityStamp.ShouldNotBeNull();
        await _flow.GoogleSignInAsync();

        // A login that read the account before the link and created its session afterwards.
        var racing = await new RefreshTokenService(
                _flow.Sessions,
                new RandomRefreshTokenGenerator(),
                Microsoft.Extensions.Options.Options.Create(new RefreshTokenOptions()),
                _flow.Time,
                _flow.Audit.Audit)
            .IssueForNewSessionAsync(OnlyUser.Id, stampBeforeTheLink, TestContext.Current.CancellationToken);

        (await _flow.RefreshStatusAsync(racing.Token)).ShouldBe(401);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-3/S5")]
    public async Task NonAuthoritativeEmailMatchingAPasswordAccount_Is409AndTheAccountStaysAsItWas()
    {
        const string Outlook = "anna@outlook.com";
        await _flow.RegisterAsync(Outlook);
        var session = await _flow.LoginAsync(Outlook);
        var hash = OnlyUser.PasswordHash;

        var status = await _flow.GoogleSignInStatusAsync(_flow.GoogleToken().WithEmail(Outlook).Build());

        status.ShouldBe(409);
        OnlyUser.PasswordHash.ShouldBe(hash);
        _flow.Identity.Store.LoginsOf(OnlyUser.Id).ShouldBeEmpty();
        (await _flow.RefreshStatusAsync(session.RefreshToken)).ShouldBe(200);
        _flow.Audit.AuditRecords.Single(entry => entry.Id.Id == 1404).Message.ShouldContain("Reason=LinkNotAllowed");
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-3/S5")]
    public async Task WorkspaceEmailWhoseHostedDomainMatches_IsAuthoritativeAndIsLinked()
    {
        const string Work = "anna@acme.example";
        await _flow.RegisterAsync(Work);

        var status = await _flow.GoogleSignInStatusAsync(_flow.GoogleToken().WithEmail(Work).WithHd("acme.example").Build());

        status.ShouldBe(200);
        _flow.Identity.Store.LoginsOf(OnlyUser.Id).ShouldHaveSingleItem();
        OnlyUser.PasswordHash.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-3/S5")]
    public async Task NonAuthoritativeEmailWithoutAnAccount_CreatesANewGoogleAccount()
    {
        var status = await _flow.GoogleSignInStatusAsync(_flow.GoogleToken().WithEmail("anna@outlook.com").Build());

        status.ShouldBe(200);
        OnlyUser.Email.ShouldBe("anna@outlook.com");
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-3/S7")]
    public async Task Link_OfOnePasswordAccount_LeavesAnotherUsersAccountPasswordAndSessionsUntouched()
    {
        await _flow.RegisterAsync(Email);
        await _flow.RegisterAsync("ben@gmail.com");
        var ben = await _flow.LoginAsync("ben@gmail.com");
        var benUser = _flow.Identity.Store.Users.Single(user => user.Email == "ben@gmail.com");
        var benHash = benUser.PasswordHash;

        await _flow.GoogleSignInAsync();

        benUser.PasswordHash.ShouldBe(benHash);
        _flow.Identity.Store.LoginsOf(benUser.Id).ShouldBeEmpty();
        (await _flow.RefreshStatusAsync(ben.RefreshToken)).ShouldBe(200);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-3/S8")]
    public async Task Link_NeverChangesRoles()
    {
        await _flow.RegisterAsync(Email);
        (await _flow.Identity.UserManager.AddToRoleAsync(OnlyUser, RoleNames.Moderator)).Succeeded.ShouldBeTrue();

        var tokens = await _flow.GoogleSignInAsync();

        RolesOf(tokens).ShouldBe(["User", "Moderator"], ignoreOrder: true);
        _flow.Identity.Store.RolesOf(OnlyUser.Id).ShouldBe(["User", "Moderator"], ignoreOrder: true);
    }

    // ---- proofs that must fail ----

    [Fact]
    [Trait("AC", "FEAT-003/US-2/S1")]
    public async Task ReplayOfTheSameProof_IsRejectedTheSecondTimeAndAuditedAsReplay()
    {
        var token = _flow.GoogleToken().Build();
        await _flow.GoogleSignInAsync(token);

        (await _flow.GoogleSignInStatusAsync(token)).ShouldBe(401);

        _flow.Identity.Store.Users.ShouldHaveSingleItem();
        _flow.Sessions.Sessions.ShouldHaveSingleItem();
        _flow.Audit.AuditRecords[^1].Message.ShouldContain("Reason=Replay");
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-2/S1")]
    public async Task ForgedTokenOrWrongAudience_Is401WithTheGenericTextAndNoAccountIsCreated()
    {
        var forged = await _flow.GoogleSignInResultAsync(_flow.GoogleToken().SignedWithTheAttackersKey().Build());
        var wrongAudience = await _flow.GoogleSignInResultAsync(_flow.GoogleToken().WithAudience(TestGoogleTokens.OtherClientId).Build());

        forged.Result.ShouldBeOfType<ProblemHttpResult>().ProblemDetails.Detail.ShouldBe("Google sign-in failed.");
        wrongAudience.Result.ShouldBeOfType<ProblemHttpResult>().ProblemDetails.Detail.ShouldBe("Google sign-in failed.");
        _flow.Identity.Store.Users.ShouldBeEmpty();
        _flow.GoogleRedemptions.Count.ShouldBe(0);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-2/S1")]
    public async Task WrongNonceVerifier_Is401AndTheProofIsNotRedeemed()
    {
        var token = _flow.GoogleToken().Build();

        (await _flow.GoogleSignInStatusAsync(token, OtherVerifier)).ShouldBe(401);
        (await _flow.GoogleSignInStatusAsync(token)).ShouldBe(200);

        _flow.GoogleRedemptions.Count.ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-2/S2")]
    public async Task UnverifiedEmail_IsToldOnlyForAnOtherwiseValidTokenAndCreatesNothing()
    {
        var result = await _flow.GoogleSignInResultAsync(_flow.GoogleToken().WithEmailVerified(false).Build());

        result.Result.ShouldBeOfType<ProblemHttpResult>().ProblemDetails.Detail.ShouldBe("Your Google email address is not verified.");
        _flow.Identity.Store.Users.ShouldBeEmpty();
        _flow.GoogleRedemptions.Count.ShouldBe(0);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-2/S2")]
    [Trait("AC", "FEAT-003/US-3/S4")]
    public async Task UnverifiedEmailOfAnExistingPasswordAccount_LinksNothing()
    {
        await _flow.RegisterAsync(Email);
        var hash = OnlyUser.PasswordHash;

        await _flow.GoogleSignInStatusAsync(_flow.GoogleToken().WithEmailVerified(false).Build());

        OnlyUser.PasswordHash.ShouldBe(hash);
        _flow.Identity.Store.LoginsOf(OnlyUser.Id).ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-2/S3")]
    public async Task AnotherGoogleAccountWithTheSameEmail_Is409AndNothingIsRelinked()
    {
        await _flow.GoogleSignInAsync();
        var otherAccount = _flow.GoogleToken().WithSubject("999999999999999999999").WithNonceFor(OtherVerifier).Build();

        var result = await _flow.GoogleSignInResultAsync(otherAccount, OtherVerifier);

        result.Result.ShouldBeOfType<ProblemHttpResult>().StatusCode.ShouldBe(409);
        _flow.Identity.Store.LoginsOf(OnlyUser.Id).ShouldBe([("Google", TestGoogleTokens.Subject)]);
        _flow.Identity.Store.Users.ShouldHaveSingleItem();
        _flow.Audit.AuditRecords[^1].Message.ShouldContain("Reason=SubjectConflict");
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-1/S10")]
    public async Task GoogleOutage_Is503WithRetryAfterAndPasswordLoginKeepsWorking()
    {
        await _flow.RegisterAsync("ben@example.com");
        _flow.GoogleKeys.Failure = new HttpRequestException("Google is down");

        var result = await _flow.GoogleSignInResultAsync(_flow.GoogleToken().Build());
        var password = await _flow.LoginAsync("ben@example.com");

        var retry = result.Result.ShouldBeOfType<ProblemWithRetryAfter>();
        retry.Problem.StatusCode.ShouldBe(503);
        retry.RetryAfterSeconds.ShouldBe(30);
        password.AccessToken.ShouldNotBeNullOrEmpty();
    }

    // ---- roles and logs ----

    [Fact]
    [Trait("AC", "FEAT-003/US-5/S10")]
    public async Task ARolesFieldInTheGoogleRequest_IsIgnoredAndTheRolesStayUser()
    {
        var token = _flow.GoogleToken().Build();
        var json = $$"""{"idToken":"{{token}}","nonceVerifier":"{{TestGoogleTokens.Verifier}}","roles":["Admin"],"role":"Admin"}""";
        var request = JsonSerializer.Deserialize<GoogleSignInRequest>(json, JsonSerializerOptions.Web).ShouldNotBeNull();

        var result = await _flow.Google.HandleAsync(request, TestContext.Current.CancellationToken);

        RolesOf(result.Result.ShouldBeOfType<Ok<TokenResponse>>().Value.ShouldNotBeNull()).ShouldBe(["User"]);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-2/S5")]
    [Trait("AC", "FEAT-003/US-11/S2")]
    public async Task WholeGoogleJourney_NeverLogsATokenAVerifierAFullEmailOrAGoogleAccountId()
    {
        await _flow.RegisterAsync(Email);
        await _flow.LoginAsync(Email);
        var good = _flow.GoogleToken().Build();
        var tokens = await _flow.GoogleSignInAsync(good);
        await _flow.GoogleSignInStatusAsync(good);
        await _flow.GoogleSignInStatusAsync(_flow.GoogleToken().SignedWithTheAttackersKey().Build());
        await _flow.GoogleSignInStatusAsync(_flow.GoogleToken().WithEmailVerified(false).Build());
        await _flow.GoogleSignInStatusAsync(_flow.GoogleToken().WithSubject("777").WithNonceFor(OtherVerifier).Build(), OtherVerifier);
        _flow.GoogleKeys.Failure = new HttpRequestException(good);
        await _flow.GoogleSignInStatusAsync(_flow.GoogleToken().Build());

        var secrets = new List<string>
        {
            good, TestGoogleTokens.Verifier, OtherVerifier, TestGoogleTokens.NonceFor(TestGoogleTokens.Verifier), Email, TestGoogleTokens.Subject,
            tokens.AccessToken, tokens.RefreshToken, "eyJ", Password,
        };
        var records = _flow.Audit.Logs.GetSnapshot();
        records.ShouldNotBeEmpty();
        foreach (var record in records)
        {
            var texts = new List<string> { record.Message, record.Exception?.ToString() ?? string.Empty };
            texts.AddRange((record.StructuredState ?? []).Select(pair => pair.Value ?? string.Empty));
            texts.AddRange(record.Scopes.Select(scope => scope?.ToString() ?? string.Empty));
            foreach (var text in texts)
            {
                foreach (var secret in secrets)
                {
                    text.ShouldNotContain(secret, Shouldly.Case.Sensitive, $"log event {record.Id.Id} must not contain a secret");
                }
            }
        }
    }
}
