using System.Reflection;
using System.Security.Claims;
using AIAnimalFind.Web.Auth;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace AIAnimalFind.Web.UnitTests.Auth;

/// <summary><see cref="SignInService.SignInWithGoogleAsync"/>: the same cookie sign-in as the password flows, after Auth accepted the proof.</summary>
public sealed class SignInServiceGoogleTests
{
    private const string IdToken = "eyJhbGciOiJSUzI1NiJ9.google-payload.google-signature";
    private const string Verifier = "dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXk";
    private const string GoogleEmail = "owner.of.pets@example.org";

    private static readonly Guid _userId = Guid.Parse("3f2c1a5e-7a0b-4c53-9f38-5f6c7a1d2b10");

    private readonly Mock<IAuthApiClient> _client = new(MockBehavior.Strict);
    private readonly Mock<IAuthenticationService> _authentication = new();
    private readonly FakeLogger<SignInService> _logger = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 10, 12, 8, 0, 0, TimeSpan.Zero));
    private readonly DefaultHttpContext _http = new();
    private ClaimsPrincipal? _signedIn;
    private AuthenticationProperties? _properties;

    public SignInServiceGoogleTests()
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

    private static AuthMe Me(params string[] roles) => new(_userId, GoogleEmail, roles.Length == 0 ? ["User"] : roles);

    private static AuthResult<AuthTokenPair> Fail(int status, TimeSpan? retryAfter = null, bool notVerified = false, string? traceId = null) =>
        AuthResult<AuthTokenPair>.Failed(new AuthCallFailure(status, AuthCallFailure.NoFieldErrors, retryAfter, traceId, null, notVerified));

    private void SetupGoogle(AuthResult<AuthTokenPair> result) =>
        _client.Setup(c => c.GoogleSignInAsync(IdToken, Verifier, It.IsAny<CancellationToken>())).ReturnsAsync(result);

    private void SetupMeOk(params string[] roles) =>
        _client.Setup(c => c.MeAsync("AT-secret-1", It.IsAny<CancellationToken>())).ReturnsAsync(AuthResult<AuthMe>.Success(Me(roles)));

    [Fact]
    [Trait("AC", "FEAT-004/US-3/S1")]
    [Trait("AC", "FEAT-004/US-3/S2")]
    [Trait("AC", "FEAT-004/US-3/S11")]
    public async Task SignInWithGoogleAsync_Success_ReadsMeSetsTheCookieWithExactlyTheRolesAuthReturns()
    {
        SetupGoogle(AuthResult<AuthTokenPair>.Success(Pair()));
        SetupMeOk("User", "Admin");

        var outcome = await Service().SignInWithGoogleAsync(_http, IdToken, Verifier, null, CancellationToken.None);

        outcome.ShouldBe(new SignInOutcome.Succeeded("/account"));
        _signedIn.ShouldNotBeNull();
        _signedIn.FindFirst("email")!.Value.ShouldBe(GoogleEmail);
        _signedIn.FindAll("role").Select(c => c.Value).ShouldBe(["User", "Admin"]);
        _properties!.IsPersistent.ShouldBeTrue();
        _properties.ExpiresUtc.ShouldBe(_time.GetUtcNow().AddDays(14));
        _client.Verify(c => c.GoogleSignInAsync(IdToken, Verifier, It.IsAny<CancellationToken>()), Times.Once);
        _client.Verify(c => c.MeAsync("AT-secret-1", It.IsAny<CancellationToken>()), Times.Once);
        _client.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-3/S11")]
    public void SignInWithGoogleAsync_TheClientContract_HasNoWayToSendARole()
    {
        var parameters = typeof(IAuthApiClient).GetMethod(nameof(IAuthApiClient.GoogleSignInAsync))!.GetParameters();

        parameters.Select(p => p.ParameterType).ShouldBe([typeof(string), typeof(string), typeof(CancellationToken)]);
        parameters.Select(p => p.Name).ShouldBe(["idToken", "nonceVerifier", "cancellationToken"]);
        typeof(ISignInService).GetMethod(nameof(ISignInService.SignInWithGoogleAsync))!.GetParameters().Select(p => p.Name)
            .ShouldNotContain(name => name!.Contains("role", StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [Trait("AC", "FEAT-004/US-3/S2")]
    [InlineData("/admin", "/admin")]
    [InlineData("https://evil.example/x", "/account")]
    [InlineData("//evil.example", "/account")]
    [InlineData("/login", "/account")]
    [InlineData(null, "/account")]
    public async Task SignInWithGoogleAsync_ReturnUrl_IsOnlyUsedWhenSafe(string? returnUrl, string expected)
    {
        SetupGoogle(AuthResult<AuthTokenPair>.Success(Pair()));
        SetupMeOk();

        var outcome = await Service().SignInWithGoogleAsync(_http, IdToken, Verifier, returnUrl, CancellationToken.None);

        outcome.ShouldBe(new SignInOutcome.Succeeded(expected));
    }

    [Theory]
    [Trait("AC", "FEAT-004/US-3/S5")]
    [Trait("AC", "FEAT-004/US-3/S6")]
    [Trait("AC", "FEAT-004/US-3/S7")]
    [Trait("AC", "FEAT-004/US-3/S9")]
    [InlineData(401, true, "GoogleUnverified", "Google says your email address is not verified. Verify it with Google and try again.", "google-unverified")]
    [InlineData(401, false, "GoogleRejected", "Google sign-in failed. Please try again.", "google-rejected")]
    [InlineData(404, false, "GoogleDisabled", "Google sign-in is not available right now.", "google-disabled")]
    [InlineData(409, false, "Conflict", "We could not sign you in with this Google account. Try again, or contact support if it keeps happening.", "conflict")]
    [InlineData(400, false, "Validation", "We could not read your request. Please try again.", "validation")]
    public async Task SignInWithGoogleAsync_AuthRefuses_GivesTheFixedTextAndNoCookie(int status, bool notVerified, string kindName, string text, string category)
    {
        SetupGoogle(Fail(status, notVerified: notVerified, traceId: "00-trace-01"));

        var outcome = await Service().SignInWithGoogleAsync(_http, IdToken, Verifier, null, CancellationToken.None);

        var failed = outcome.ShouldBeOfType<SignInOutcome.Failed>();
        failed.Failure.Kind.ToString().ShouldBe(kindName);
        failed.Failure.Summary.ShouldBe(text);
        _signedIn.ShouldBeNull();
        _client.Verify(c => c.GoogleSignInAsync(IdToken, Verifier, It.IsAny<CancellationToken>()), Times.Once);
        _client.VerifyNoOtherCalls();
        var record = _logger.Collector.GetSnapshot().Single(r => r.Id.Id == 7102);
        record.Message.ShouldContain("google");
        record.Message.ShouldContain(category);
        record.Message.ShouldContain("00-trace-01");
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-3/S8")]
    public async Task SignInWithGoogleAsync_Auth503_GivesTheGoogleUnavailableText()
    {
        SetupGoogle(AuthResult<AuthTokenPair>.Failed(AuthCallFailure.Unavailable(AuthUnavailableReason.ServerError, 503, "t-1")));

        var outcome = await Service().SignInWithGoogleAsync(_http, IdToken, Verifier, null, CancellationToken.None);

        var failed = outcome.ShouldBeOfType<SignInOutcome.Failed>();
        failed.Failure.Kind.ShouldBe(AuthFailureKind.GoogleUnavailable);
        failed.Failure.Summary.ShouldBe("Google sign-in is temporarily unavailable. You can still sign in with your email and password.");
        _signedIn.ShouldBeNull();
    }

    [Theory]
    [Trait("AC", "FEAT-004/US-3/S10")]
    [InlineData(45, "Too many attempts. Try again in 45 seconds.")]
    [InlineData(1800, "Too many attempts. Try again in 30 minutes.")]
    public async Task SignInWithGoogleAsync_Auth429_ShowsTheSameWaitMessageAsTheLogin(int seconds, string text)
    {
        SetupGoogle(Fail(429, retryAfter: TimeSpan.FromSeconds(seconds)));

        var outcome = await Service().SignInWithGoogleAsync(_http, IdToken, Verifier, null, CancellationToken.None);

        var failed = outcome.ShouldBeOfType<SignInOutcome.Failed>();
        failed.Failure.Kind.ShouldBe(AuthFailureKind.Throttled);
        failed.Failure.Summary.ShouldBe(text);
        failed.Failure.RetryAfter.ShouldBe(TimeSpan.FromSeconds(seconds));
    }

    [Theory]
    [Trait("AC", "FEAT-004/US-7/S1")]
    [InlineData(500)]
    [InlineData(502)]
    public async Task SignInWithGoogleAsync_OtherServerErrors_GiveTheGenericUnavailableText(int status)
    {
        SetupGoogle(AuthResult<AuthTokenPair>.Failed(AuthCallFailure.Unavailable(AuthUnavailableReason.ServerError, status)));

        var outcome = await Service().SignInWithGoogleAsync(_http, IdToken, Verifier, null, CancellationToken.None);

        outcome.ShouldBeOfType<SignInOutcome.Failed>().Failure.Summary.ShouldBe("Sign-in is temporarily unavailable. Please try again in a moment.");
    }

    [Theory]
    [Trait("AC", "FEAT-004/US-7/S1")]
    [InlineData("Timeout")]
    [InlineData("ConnectionFailed")]
    [InlineData("InvalidResponse")]
    public async Task SignInWithGoogleAsync_NoUsableAnswer_GivesTheGenericUnavailableText(string reasonName)
    {
        var reason = Enum.Parse<AuthUnavailableReason>(reasonName);
        SetupGoogle(AuthResult<AuthTokenPair>.Failed(AuthCallFailure.Unavailable(reason)));

        var outcome = await Service().SignInWithGoogleAsync(_http, IdToken, Verifier, null, CancellationToken.None);

        var failed = outcome.ShouldBeOfType<SignInOutcome.Failed>();
        failed.Failure.Kind.ShouldBe(AuthFailureKind.Unavailable);
        failed.Failure.Summary.ShouldBe("Sign-in is temporarily unavailable. Please try again in a moment.");
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-3/S1")]
    public async Task SignInWithGoogleAsync_MeFails_RevokesTheNewSessionAndSignsNobodyIn()
    {
        SetupGoogle(AuthResult<AuthTokenPair>.Success(Pair()));
        _client.Setup(c => c.MeAsync("AT-secret-1", It.IsAny<CancellationToken>()))
            .ReturnsAsync(AuthResult<AuthMe>.Failed(AuthCallFailure.Unavailable(AuthUnavailableReason.Timeout, traceId: "t-me")));
        _client.Setup(c => c.LogoutAsync("AT-secret-1", "RT-secret-1", It.IsAny<CancellationToken>()))
            .ReturnsAsync(AuthResult<AuthUnit>.Success(new AuthUnit()));

        var outcome = await Service().SignInWithGoogleAsync(_http, IdToken, Verifier, null, CancellationToken.None);

        outcome.ShouldBeOfType<SignInOutcome.Failed>().Failure.Summary.ShouldBe("Sign-in is temporarily unavailable. Please try again in a moment.");
        _signedIn.ShouldBeNull();
        _client.Verify(c => c.LogoutAsync("AT-secret-1", "RT-secret-1", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-3/S3")]
    [Trait("AC", "FEAT-004/US-8/S5")]
    public async Task SignInWithGoogleAsync_NeverLogsTheIdTokenTheVerifierATokenOrTheFullEmail()
    {
        SetupGoogle(AuthResult<AuthTokenPair>.Success(Pair()));
        SetupMeOk();
        await Service().SignInWithGoogleAsync(_http, IdToken, Verifier, null, CancellationToken.None);
        SetupGoogle(Fail(401, notVerified: true, traceId: "t-1"));
        await Service().SignInWithGoogleAsync(_http, IdToken, Verifier, null, CancellationToken.None);

        var logged = string.Join('\n', _logger.Collector.GetSnapshot().Select(r => r.Message + " " + string.Join(' ', r.StructuredState?.Select(p => p.Value) ?? [])));
        logged.ShouldContain("o***@example.org");
        logged.ShouldNotContain(IdToken);
        logged.ShouldNotContain(Verifier);
        logged.ShouldNotContain("eyJ");
        logged.ShouldNotContain("AT-secret-1");
        logged.ShouldNotContain("RT-secret-1");
        logged.ShouldNotContain(GoogleEmail);
        _logger.Collector.GetSnapshot().Select(r => r.Id.Id).ShouldBe([7101, 7102]);
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-3/S3")]
    public void SignInService_KeepsNoCopyOfTheIdTokenOrTheVerifier()
    {
        const BindingFlags all = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        foreach (var type in new[] { typeof(SignInService), typeof(SignInOutcome), typeof(SignInOutcome.Succeeded), typeof(SignInOutcome.Failed), typeof(AuthFailure) })
        {
            var names = type.GetFields(all).Where(f => !f.IsLiteral).Select(f => f.Name).Concat(type.GetProperties(all).Select(p => p.Name)).ToList();
            names.ShouldNotContain(n => n.Contains("verifier", StringComparison.OrdinalIgnoreCase), type.Name);
            names.ShouldNotContain(n => n.Contains("idtoken", StringComparison.OrdinalIgnoreCase), type.Name);
        }
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-3/S1")]
    public async Task SignInWithGoogleAsync_NullContext_Throws()
    {
        await Should.ThrowAsync<ArgumentNullException>(() => Service().SignInWithGoogleAsync(null!, IdToken, Verifier, null, CancellationToken.None));
        await Should.ThrowAsync<ArgumentException>(() => Service().SignInWithGoogleAsync(_http, string.Empty, Verifier, null, CancellationToken.None));
        await Should.ThrowAsync<ArgumentException>(() => Service().SignInWithGoogleAsync(_http, IdToken, string.Empty, null, CancellationToken.None));
    }
}
