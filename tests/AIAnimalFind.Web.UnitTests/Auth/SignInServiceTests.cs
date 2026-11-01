using System.Reflection;
using System.Security.Claims;
using AIAnimalFind.Web.Auth;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace AIAnimalFind.Web.UnitTests.Auth;

public sealed class SignInServiceTests
{
    private const string Email = "anna.k@example.com";
    private const string Password = "Sunny-Meadow-42";

    private static readonly Guid _userId = Guid.Parse("3f2c1a5e-7a0b-4c53-9f38-5f6c7a1d2b10");
    private static readonly string[] _userRole = ["User"];

    private readonly Mock<IAuthApiClient> _client = new(MockBehavior.Strict);
    private readonly Mock<IAuthenticationService> _authentication = new();
    private readonly FakeLogger<SignInService> _logger = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 10, 12, 8, 0, 0, TimeSpan.Zero));
    private readonly DefaultHttpContext _http = new();
    private ClaimsPrincipal? _signedIn;
    private AuthenticationProperties? _properties;

    public SignInServiceTests()
    {
        _authentication
            .Setup(a => a.SignInAsync(_http, SessionCookie.Scheme, It.IsAny<ClaimsPrincipal>(), It.IsAny<AuthenticationProperties>()))
            .Callback<HttpContext, string?, ClaimsPrincipal, AuthenticationProperties?>((_, _, principal, properties) =>
            {
                _signedIn = principal;
                _properties = properties;
            })
            .Returns(Task.CompletedTask);
        _http.RequestServices = new ServiceCollection().AddSingleton(_authentication.Object).BuildServiceProvider();
    }

    private SignInService Service() => new(_client.Object, new SessionTicketFactory(_time), _logger);

    private static AuthTokenPair Pair() => new("AT-secret-1", "RT-secret-1", 900, 14 * 24 * 3600);

    private static AuthMe Me(params string[] roles) => new(_userId, Email, roles.Length == 0 ? _userRole : roles);

    private static AuthResult<T> Fail<T>(int status, TimeSpan? retryAfter = null, IReadOnlyDictionary<string, string[]>? fields = null, string? traceId = null) =>
        AuthResult<T>.Failed(new AuthCallFailure(status, fields ?? AuthCallFailure.NoFieldErrors, retryAfter, traceId, null));

    private static AuthResult<T> Down<T>() => AuthResult<T>.Failed(AuthCallFailure.Unavailable(AuthUnavailableReason.Timeout));

    private void SetupLoginOk() => _client.Setup(c => c.LoginAsync(Email, Password, It.IsAny<CancellationToken>())).ReturnsAsync(AuthResult<AuthTokenPair>.Success(Pair()));

    private void SetupMeOk(params string[] roles) => _client.Setup(c => c.MeAsync("AT-secret-1", It.IsAny<CancellationToken>())).ReturnsAsync(AuthResult<AuthMe>.Success(Me(roles)));

    private void SetupRegisterOk() => _client.Setup(c => c.RegisterAsync(Email, Password, It.IsAny<CancellationToken>())).ReturnsAsync(AuthResult<RegisterResult>.Success(new RegisterResult(true)));

    private void SetupLogout() => _client.Setup(c => c.LogoutAsync("AT-secret-1", "RT-secret-1", It.IsAny<CancellationToken>())).ReturnsAsync(AuthResult<AuthUnit>.Success(new AuthUnit()));

    [Fact]
    [Trait("AC", "FEAT-004/US-2/S1")]
    [Trait("AC", "FEAT-004/US-5/S4")]
    public async Task SignInWithPasswordAsync_Success_ReadsMeSetsTheCookieAndGoesToTheDefaultPage()
    {
        SetupLoginOk();
        SetupMeOk("User", "Moderator");

        var outcome = await Service().SignInWithPasswordAsync(_http, Email, Password, null, CancellationToken.None);

        outcome.ShouldBe(new SignInOutcome.Succeeded("/account"));
        _signedIn.ShouldNotBeNull();
        _signedIn.FindFirst("email")!.Value.ShouldBe(Email);
        _signedIn.FindAll("role").Select(c => c.Value).ShouldBe(["User", "Moderator"]);
        _properties!.IsPersistent.ShouldBeTrue();
        _properties.GetTokenValue("refresh_token").ShouldBe("RT-secret-1");
        _properties.ExpiresUtc.ShouldBe(_time.GetUtcNow().AddDays(14));
        _client.Verify(c => c.LoginAsync(Email, Password, It.IsAny<CancellationToken>()), Times.Once);
        _client.Verify(c => c.MeAsync("AT-secret-1", It.IsAny<CancellationToken>()), Times.Once);
        _client.VerifyNoOtherCalls();
    }

    [Theory]
    [Trait("AC", "FEAT-004/US-2/S1")]
    [Trait("AC", "FEAT-004/US-2/S6")]
    [InlineData("/admin", "/admin")]
    [InlineData("/account?x=1", "/account?x=1")]
    [InlineData("https://evil.example/x", "/account")]
    [InlineData("//evil.example", "/account")]
    [InlineData("javascript:alert(1)", "/account")]
    [InlineData("/login", "/account")]
    [InlineData("", "/account")]
    public async Task SignInWithPasswordAsync_ReturnUrl_IsOnlyUsedWhenSafe(string returnUrl, string expected)
    {
        SetupLoginOk();
        SetupMeOk();

        var outcome = await Service().SignInWithPasswordAsync(_http, Email, Password, returnUrl, CancellationToken.None);

        outcome.ShouldBe(new SignInOutcome.Succeeded(expected));
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-2/S1")]
    public async Task SignInWithPasswordAsync_EmailWithSpaces_IsTrimmedBeforeTheCall()
    {
        SetupLoginOk();
        SetupMeOk();

        var outcome = await Service().SignInWithPasswordAsync(_http, "  " + Email + " ", Password, null, CancellationToken.None);

        outcome.ShouldBeOfType<SignInOutcome.Succeeded>();
    }

    [Theory]
    [Trait("AC", "FEAT-004/US-2/S4")]
    [InlineData(null, Password, "email")]
    [InlineData("", Password, "email")]
    [InlineData(Email, null, "password")]
    [InlineData(Email, "", "password")]
    public async Task SignInWithPasswordAsync_InvalidInput_MakesNoCallToAuth(string? email, string? password, string field)
    {
        var outcome = await Service().SignInWithPasswordAsync(_http, email, password, null, CancellationToken.None);

        var failed = outcome.ShouldBeOfType<SignInOutcome.Failed>();
        failed.Failure.FieldErrors.ShouldContainKey(field);
        _client.VerifyNoOtherCalls();
        _authentication.Verify(a => a.SignInAsync(It.IsAny<HttpContext>(), It.IsAny<string?>(), It.IsAny<ClaimsPrincipal>(), It.IsAny<AuthenticationProperties?>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-2/S2")]
    [Trait("AC", "FEAT-004/US-7/S1")]
    public async Task SignInWithPasswordAsync_Unauthorized_ShowsTheSingleMessageAndSetsNoCookie()
    {
        _client.Setup(c => c.LoginAsync(Email, Password, It.IsAny<CancellationToken>())).ReturnsAsync(Fail<AuthTokenPair>(401, traceId: "trace-1"));

        var outcome = await Service().SignInWithPasswordAsync(_http, Email, Password, null, CancellationToken.None);

        var failed = outcome.ShouldBeOfType<SignInOutcome.Failed>();
        failed.Failure.Kind.ShouldBe(AuthFailureKind.InvalidCredentials);
        failed.Failure.Summary.ShouldBe("Invalid email or password.");
        _signedIn.ShouldBeNull();
        var record = _logger.Collector.GetSnapshot().Single();
        record.Id.Id.ShouldBe(7102);
        record.Message.ShouldContain("invalid-credentials");
        record.Message.ShouldContain("trace-1");
        record.Message.ShouldContain("a***@example.com");
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-2/S5")]
    public async Task SignInWithPasswordAsync_TooManyRequests_ShowsTheWaitAndCarriesIt()
    {
        _client.Setup(c => c.LoginAsync(Email, Password, It.IsAny<CancellationToken>())).ReturnsAsync(Fail<AuthTokenPair>(429, TimeSpan.FromSeconds(45)));

        var outcome = await Service().SignInWithPasswordAsync(_http, Email, Password, null, CancellationToken.None);

        var failure = outcome.ShouldBeOfType<SignInOutcome.Failed>().Failure;
        failure.Summary.ShouldBe("Too many attempts. Try again in 45 seconds.");
        failure.RetryAfter.ShouldBe(TimeSpan.FromSeconds(45));
        _logger.Collector.GetSnapshot().Single().Message.ShouldContain("throttled");
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-2/S7")]
    [Trait("AC", "FEAT-004/US-7/S1")]
    public async Task SignInWithPasswordAsync_AuthDown_ShowsTemporarilyUnavailable()
    {
        _client.Setup(c => c.LoginAsync(Email, Password, It.IsAny<CancellationToken>())).ReturnsAsync(Down<AuthTokenPair>());

        var outcome = await Service().SignInWithPasswordAsync(_http, Email, Password, null, CancellationToken.None);

        outcome.ShouldBeOfType<SignInOutcome.Failed>().Failure.Summary.ShouldBe("Sign-in is temporarily unavailable. Please try again in a moment.");
        _logger.Collector.GetSnapshot().Single().Message.ShouldContain("unavailable");
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-1/S4")]
    public async Task SignInWithPasswordAsync_BadRequestWithFieldErrors_MapsThemToFields()
    {
        var fields = new Dictionary<string, string[]> { ["email"] = ["Email is required."] };
        _client.Setup(c => c.LoginAsync(Email, Password, It.IsAny<CancellationToken>())).ReturnsAsync(Fail<AuthTokenPair>(400, fields: fields));

        var outcome = await Service().SignInWithPasswordAsync(_http, Email, Password, null, CancellationToken.None);

        outcome.ShouldBeOfType<SignInOutcome.Failed>().Failure.FieldErrors.ShouldContainKeyAndValue("email", "Enter your email address.");
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-5/S6")]
    [Trait("AC", "FEAT-004/US-2/S7")]
    public async Task SignInWithPasswordAsync_MeFails_RevokesTheNewSessionOnceAndSetsNoCookie()
    {
        SetupLoginOk();
        _client.Setup(c => c.MeAsync("AT-secret-1", It.IsAny<CancellationToken>())).ReturnsAsync(Down<AuthMe>());
        SetupLogout();

        var outcome = await Service().SignInWithPasswordAsync(_http, Email, Password, null, CancellationToken.None);

        outcome.ShouldBeOfType<SignInOutcome.Failed>().Failure.Kind.ShouldBe(AuthFailureKind.Unavailable);
        _client.Verify(c => c.LogoutAsync("AT-secret-1", "RT-secret-1", It.IsAny<CancellationToken>()), Times.Once);
        _signedIn.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-1/S1")]
    public async Task RegisterAndSignInAsync_Success_RegistersThenLogsInWithTheSameValuesThenReadsMe()
    {
        SetupRegisterOk();
        SetupLoginOk();
        SetupMeOk();

        var outcome = await Service().RegisterAndSignInAsync(_http, Email, Password, null, CancellationToken.None);

        outcome.ShouldBe(new SignInOutcome.Succeeded("/account/email-verification?sent=1"));
        _client.Verify(c => c.RegisterAsync(Email, Password, It.IsAny<CancellationToken>()), Times.Once);
        _client.Verify(c => c.LoginAsync(Email, Password, It.IsAny<CancellationToken>()), Times.Once);
        _client.Verify(c => c.MeAsync("AT-secret-1", It.IsAny<CancellationToken>()), Times.Once);
        _client.VerifyNoOtherCalls();
        _signedIn!.FindAll("role").Select(c => c.Value).ShouldBe(["User"]);
        var events = _logger.Collector.GetSnapshot().Select(r => r.Id.Id).ToList();
        events.ShouldBe([7103, 7101]);
        _logger.Collector.GetSnapshot()[1].Message.ShouldContain("register");
    }

    [Theory]
    [Trait("AC", "FEAT-004/US-1/S8")]
    [InlineData(401)]
    [InlineData(429)]
    [InlineData(0)]
    public async Task RegisterAndSignInAsync_CreatedButLoginFails_AsksToSignInWithoutAnyPassword(int status)
    {
        SetupRegisterOk();
        _client.Setup(c => c.LoginAsync(Email, Password, It.IsAny<CancellationToken>()))
            .ReturnsAsync(status == 0 ? Down<AuthTokenPair>() : Fail<AuthTokenPair>(status, status == 429 ? TimeSpan.FromSeconds(30) : null));

        var outcome = await Service().RegisterAndSignInAsync(_http, Email, Password, null, CancellationToken.None);

        outcome.ShouldBe(new SignInOutcome.AccountCreatedPleaseSignIn(Email));
        _client.Verify(c => c.MeAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        _signedIn.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-1/S8")]
    public async Task RegisterAndSignInAsync_CreatedLoginWorksButMeFails_StillAsksToSignIn()
    {
        SetupRegisterOk();
        SetupLoginOk();
        _client.Setup(c => c.MeAsync("AT-secret-1", It.IsAny<CancellationToken>())).ReturnsAsync(Fail<AuthMe>(500));
        SetupLogout();

        var outcome = await Service().RegisterAndSignInAsync(_http, Email, Password, null, CancellationToken.None);

        outcome.ShouldBe(new SignInOutcome.AccountCreatedPleaseSignIn(Email));
        _client.Verify(c => c.LogoutAsync("AT-secret-1", "RT-secret-1", It.IsAny<CancellationToken>()), Times.Once);
        _signedIn.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-1/S5")]
    public async Task RegisterAndSignInAsync_Conflict_ShowsTheDuplicateMessageAndDoesNotLogIn()
    {
        _client.Setup(c => c.RegisterAsync(Email, Password, It.IsAny<CancellationToken>())).ReturnsAsync(Fail<RegisterResult>(409));

        var outcome = await Service().RegisterAndSignInAsync(_http, Email, Password, null, CancellationToken.None);

        var failure = outcome.ShouldBeOfType<SignInOutcome.Failed>().Failure;
        failure.Kind.ShouldBe(AuthFailureKind.Conflict);
        failure.Summary.ShouldBe("An account with this email already exists.");
        _client.Verify(c => c.RegisterAsync(Email, Password, It.IsAny<CancellationToken>()), Times.Once);
        _client.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-1/S6")]
    public async Task RegisterAndSignInAsync_TooManyRequests_ShowsTheSignUpWait()
    {
        _client.Setup(c => c.RegisterAsync(Email, Password, It.IsAny<CancellationToken>())).ReturnsAsync(Fail<RegisterResult>(429, TimeSpan.FromSeconds(1800)));

        var outcome = await Service().RegisterAndSignInAsync(_http, Email, Password, null, CancellationToken.None);

        var failure = outcome.ShouldBeOfType<SignInOutcome.Failed>().Failure;
        failure.Summary.ShouldBe("Too many sign-up attempts. Try again in 30 minutes.");
        failure.RetryAfter.ShouldBe(TimeSpan.FromSeconds(1800));
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-1/S4")]
    public async Task RegisterAndSignInAsync_ServerFieldErrors_AreMappedToFields()
    {
        var fields = new Dictionary<string, string[]> { ["password"] = ["Password must contain at least one digit."] };
        _client.Setup(c => c.RegisterAsync(Email, Password, It.IsAny<CancellationToken>())).ReturnsAsync(Fail<RegisterResult>(400, fields: fields));

        var outcome = await Service().RegisterAndSignInAsync(_http, Email, Password, null, CancellationToken.None);

        outcome.ShouldBeOfType<SignInOutcome.Failed>().Failure.FieldErrors.ShouldContainKeyAndValue("password", "Password needs at least one digit.");
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-7/S1")]
    public async Task RegisterAndSignInAsync_AuthDown_ShowsTemporarilyUnavailable()
    {
        _client.Setup(c => c.RegisterAsync(Email, Password, It.IsAny<CancellationToken>())).ReturnsAsync(Down<RegisterResult>());

        var outcome = await Service().RegisterAndSignInAsync(_http, Email, Password, null, CancellationToken.None);

        outcome.ShouldBeOfType<SignInOutcome.Failed>().Failure.Kind.ShouldBe(AuthFailureKind.Unavailable);
    }

    [Theory]
    [Trait("AC", "FEAT-004/US-1/S3")]
    [InlineData("anna.k@", Password, "email")]
    [InlineData(Email, "Short1", "password")]
    [InlineData(Email, Email, "password")]
    public async Task RegisterAndSignInAsync_InvalidInput_MakesNoCallToAuth(string email, string password, string field)
    {
        var outcome = await Service().RegisterAndSignInAsync(_http, email, password, null, CancellationToken.None);

        outcome.ShouldBeOfType<SignInOutcome.Failed>().Failure.FieldErrors.ShouldContainKey(field);
        _client.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-1/S1")]
    public async Task RegisterAndSignInAsync_ReturnUrl_IsValidatedLikeALogin()
    {
        SetupRegisterOk();
        SetupLoginOk();
        SetupMeOk();

        var outcome = await Service().RegisterAndSignInAsync(_http, Email, Password, "//evil.example", CancellationToken.None);

        // FEAT-013: a new account always lands on the verification status page; a foreign return URL never gets a say.
        outcome.ShouldBe(new SignInOutcome.Succeeded("/account/email-verification?sent=1"));
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-8/S5")]
    public async Task Flows_Logs_NeverContainThePasswordTokensOrTheFullEmail()
    {
        SetupRegisterOk();
        SetupLoginOk();
        SetupMeOk();
        var service = Service();
        _client.Setup(c => c.LoginAsync(Email, "wrong", It.IsAny<CancellationToken>())).ReturnsAsync(Fail<AuthTokenPair>(401));
        await service.RegisterAndSignInAsync(_http, Email, Password, null, CancellationToken.None);
        await service.SignInWithPasswordAsync(_http, Email, "wrong", null, CancellationToken.None);
        _client.Setup(c => c.LoginAsync(Email, "Other-Password-1", It.IsAny<CancellationToken>())).ReturnsAsync(Fail<AuthTokenPair>(401, traceId: "t-1"));
        await service.SignInWithPasswordAsync(_http, Email, "Other-Password-1", null, CancellationToken.None);

        var logged = string.Join('\n', _logger.Collector.GetSnapshot().Select(r => r.Message));
        logged.ShouldNotBeNullOrEmpty();
        logged.ShouldNotContain(Password);
        logged.ShouldNotContain("Other-Password-1");
        logged.ShouldNotContain("AT-secret-1");
        logged.ShouldNotContain("RT-secret-1");
        logged.ShouldNotContain("eyJ");
        logged.ShouldNotContain(Email);
        logged.ShouldContain("a***@example.com");
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-1/S1")]
    public void ServiceAndOutcomes_HaveNoPasswordMember()
    {
        var types = new[] { typeof(SignInService), typeof(SignInOutcome), typeof(SignInOutcome.Succeeded), typeof(SignInOutcome.Failed), typeof(SignInOutcome.AccountCreatedPleaseSignIn), typeof(AuthFailure) };
        const BindingFlags all = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        foreach (var type in types)
        {
            type.GetFields(all).Where(f => !f.IsLiteral).Select(f => f.Name).ShouldNotContain(n => n.Contains("password", StringComparison.OrdinalIgnoreCase), type.Name);
            type.GetProperties(all).Select(p => p.Name).ShouldNotContain(n => n.Contains("password", StringComparison.OrdinalIgnoreCase), type.Name);
        }

        // The only strings kept by an outcome are the redirect path and the email.
        typeof(SignInOutcome.AccountCreatedPleaseSignIn).GetProperties().Where(p => p.PropertyType == typeof(string)).Select(p => p.Name).ShouldBe(["Email"]);
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-2/S1")]
    public async Task Flows_NullHttpContext_Throws()
    {
        await Should.ThrowAsync<ArgumentNullException>(async () => await Service().SignInWithPasswordAsync(null!, Email, Password, null, CancellationToken.None));
        await Should.ThrowAsync<ArgumentNullException>(async () => await Service().RegisterAndSignInAsync(null!, Email, Password, null, CancellationToken.None));
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-1/S2")]
    [Trait("AC", "FEAT-013/US-1/S3")]
    public async Task RegisterAndSignInAsync_MailNotSent_StillSignsIn_AndRedirectsWithSentZero()
    {
        _client.Setup(c => c.RegisterAsync(Email, Password, It.IsAny<CancellationToken>())).ReturnsAsync(AuthResult<RegisterResult>.Success(new RegisterResult(false)));
        SetupLoginOk();
        SetupMeOk();

        var outcome = await Service().RegisterAndSignInAsync(_http, Email, Password, null, CancellationToken.None);

        outcome.ShouldBe(new SignInOutcome.Succeeded("/account/email-verification?sent=0"));
        _signedIn.ShouldNotBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-1/S4")]
    public async Task RegisterAndSignInAsync_DuplicateAddress_Shows409Text_AndIssuesNoSession()
    {
        _client.Setup(c => c.RegisterAsync(Email, Password, It.IsAny<CancellationToken>())).ReturnsAsync(Fail<RegisterResult>(409));

        var outcome = await Service().RegisterAndSignInAsync(_http, Email, Password, null, CancellationToken.None);

        outcome.ShouldBeOfType<SignInOutcome.Failed>().Failure.Summary.ShouldBe("An account with this email already exists.");
        _signedIn.ShouldBeNull();
        _client.Verify(c => c.LoginAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-4/S1")]
    public async Task SignInWithPassword_TakesTheVerifiedStateFromMe_IntoTheSessionClaim()
    {
        SetupLoginOk();
        _client.Setup(c => c.MeAsync("AT-secret-1", It.IsAny<CancellationToken>())).ReturnsAsync(AuthResult<AuthMe>.Success(new AuthMe(_userId, Email, _userRole, true)));

        await Service().SignInWithPasswordAsync(_http, Email, Password, null, CancellationToken.None);

        _signedIn!.FindFirst("email_verified")!.Value.ShouldBe("true");
    }
}
