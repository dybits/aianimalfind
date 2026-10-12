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

/// <summary>QA edge cases for the Google flow behind the button: the mapping matrix, the service under odd answers, parallel sign-ins.</summary>
public sealed class GoogleFlowEdgeCaseTests
{
    private const string IdToken = "eyJhbGciOiJSUzI1NiJ9.google-payload.google-signature";
    private const string Verifier = "dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXk";

    private static readonly Guid _userId = Guid.Parse("3f2c1a5e-7a0b-4c53-9f38-5f6c7a1d2b10");

    private readonly Mock<IAuthApiClient> _client = new(MockBehavior.Strict);
    private readonly Mock<IAuthenticationService> _authentication = new();
    private readonly FakeLogger<SignInService> _logger = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 10, 12, 8, 0, 0, TimeSpan.Zero));

    private SignInService Service() => new(_client.Object, new SessionTicketFactory(_time), _logger);

    private DefaultHttpContext NewHttp()
    {
        var http = new DefaultHttpContext();
        _authentication
            .Setup(a => a.SignInAsync(http, SessionCookie.Scheme, It.IsAny<ClaimsPrincipal>(), It.IsAny<AuthenticationProperties>()))
            .Returns(Task.CompletedTask);
        http.RequestServices = new ServiceCollection().AddSingleton(_authentication.Object).BuildServiceProvider();
        return http;
    }

    private static AuthResult<AuthTokenPair> Fail(int status, bool notVerified = false) =>
        AuthResult<AuthTokenPair>.Failed(new AuthCallFailure(status, AuthCallFailure.NoFieldErrors, null, null, null, notVerified));

    private static AuthResult<AuthTokenPair> ServerError(int status) =>
        AuthResult<AuthTokenPair>.Failed(AuthCallFailure.Unavailable(AuthUnavailableReason.ServerError, status));

    private static IEnumerable<string> AllGoogleTexts() =>
    [
        UiText.GoogleNotAvailable, UiText.GoogleEmailNotVerified, UiText.GoogleFailed, UiText.GoogleConflict, UiText.GoogleUnavailable,
    ];

    // ---- mapping matrix ----

    [Fact]
    [Trait("AC", "FEAT-004/US-7/S1")]
    [Trait("AC", "FEAT-004/US-3/S5")]
    public void Map_EveryStatusForTheGoogleFlow_GivesOneFixedTextAndNeverAnAccountDetail()
    {
        var known = typeof(UiText).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(f => f is { IsLiteral: true } && f.FieldType == typeof(string)).Select(f => (string)f.GetRawConstantValue()!).ToHashSet();
        known.Add(UiText.Throttled("45 seconds"));
        known.Add(UiText.SignUpThrottled("45 seconds"));

        foreach (var flag in new[] { false, true })
        {
            for (var status = 100; status < 600; status++)
            {
                var failure = AuthProblemMapper.Map(AuthFlow.Google, status, null, TimeSpan.FromSeconds(45), flag);

                failure.Summary.ShouldNotBeNull($"status {status}");
                known.ShouldContain(failure.Summary!, $"status {status}, flag {flag}");
            }
        }
    }

    [Theory]
    [Trait("AC", "FEAT-004/US-3/S5")]
    [InlineData(200)]
    [InlineData(400)]
    [InlineData(403)]
    [InlineData(409)]
    [InlineData(429)]
    [InlineData(500)]
    [InlineData(503)]
    public void Map_TheNotVerifiedFlag_OnlyChangesAGoogle401(int status)
    {
        AuthProblemMapper.Map(AuthFlow.Google, status, null, TimeSpan.FromSeconds(5), googleEmailNotVerified: true)
            .ShouldBe(AuthProblemMapper.Map(AuthFlow.Google, status, null, TimeSpan.FromSeconds(5), googleEmailNotVerified: false));
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-2/S2")]
    [Trait("AC", "FEAT-004/BR-2")]
    public void Map_PasswordFlowsNeverShowAGoogleText_EvenWhenTheGoogleFlagIsSet()
    {
        foreach (var flow in new[] { AuthFlow.Login, AuthFlow.Register })
        {
            foreach (var status in new[] { 401, 404, 409, 503 })
            {
                var summary = AuthProblemMapper.Map(flow, status, null, null, googleEmailNotVerified: true).Summary;

                AllGoogleTexts().ShouldNotContain(summary!, $"{flow} {status}");
            }
        }
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-3/S10")]
    public void Map_Google429_UsesTheSameWordingAsTheLoginForEveryWait()
    {
        foreach (var seconds in new[] { 1, 45, 120, 121, 3600 })
        {
            var wait = TimeSpan.FromSeconds(seconds);
            AuthProblemMapper.Map(AuthFlow.Google, 429, null, wait).ShouldBe(AuthProblemMapper.Map(AuthFlow.Login, 429, null, wait));
        }
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-3/S9")]
    public void Map_GoogleBadRequest_ShowsTheGenericCouldNotReadTextWhateverFieldsAuthNames()
    {
        var fields = new Dictionary<string, string[]> { ["idToken"] = ["IdToken is required."], ["nonceVerifier"] = ["NonceVerifier is required."] };

        AuthProblemMapper.Map(AuthFlow.Google, 400, fields).Summary.ShouldBe(UiText.BadRequest);
    }

    // ---- service ----

    [Theory]
    [Trait("AC", "FEAT-004/US-3/S8")]
    [InlineData(500)]
    [InlineData(502)]
    [InlineData(504)]
    public async Task SignInWithGoogleAsync_AuthServerErrorOtherThan503_GivesTheGenericTextNotTheGoogleOne(int status)
    {
        _client.Setup(c => c.GoogleSignInAsync(IdToken, Verifier, It.IsAny<CancellationToken>())).ReturnsAsync(ServerError(status));

        var outcome = await Service().SignInWithGoogleAsync(NewHttp(), IdToken, Verifier, null, CancellationToken.None);

        outcome.ShouldBeOfType<SignInOutcome.Failed>().Failure.Summary.ShouldBe(UiText.Unavailable);
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-3/S8")]
    public async Task SignInWithGoogleAsync_AuthDoesNotAnswer_GivesTheGenericTextAndSetsNoCookie()
    {
        var http = NewHttp();
        _client.Setup(c => c.GoogleSignInAsync(IdToken, Verifier, It.IsAny<CancellationToken>()))
            .ReturnsAsync(AuthResult<AuthTokenPair>.Failed(AuthCallFailure.Unavailable(AuthUnavailableReason.Timeout)));

        var outcome = await Service().SignInWithGoogleAsync(http, IdToken, Verifier, null, CancellationToken.None);

        outcome.ShouldBeOfType<SignInOutcome.Failed>().Failure.Summary.ShouldBe(UiText.Unavailable);
        _authentication.Verify(a => a.SignInAsync(It.IsAny<HttpContext>(), It.IsAny<string>(), It.IsAny<ClaimsPrincipal>(), It.IsAny<AuthenticationProperties>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-3/S3")]
    public async Task SignInWithGoogleAsync_TokenAndVerifier_AreForwardedExactlyAsGiven()
    {
        const string odd = "  header.payload.signature\t";
        _client.Setup(c => c.GoogleSignInAsync(odd, Verifier, It.IsAny<CancellationToken>())).ReturnsAsync(Fail(401));

        await Service().SignInWithGoogleAsync(NewHttp(), odd, Verifier, null, CancellationToken.None);

        _client.Verify(c => c.GoogleSignInAsync(odd, Verifier, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [Trait("AC", "FEAT-004/US-3/S3")]
    [InlineData(null, "verifier")]
    [InlineData("", "verifier")]
    [InlineData("token", null)]
    [InlineData("token", "")]
    public async Task SignInWithGoogleAsync_MissingProof_ThrowsBeforeAnyCall(string? token, string? verifier)
    {
        await Should.ThrowAsync<ArgumentException>(() => Service().SignInWithGoogleAsync(NewHttp(), token!, verifier!, null, CancellationToken.None));

        _client.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-3/S11")]
    public async Task SignInWithGoogleAsync_AccountWithAdminRole_ReceivesExactlyTheRolesAuthReported()
    {
        var http = NewHttp();
        ClaimsPrincipal? principal = null;
        _authentication.Reset();
        _authentication.Setup(a => a.SignInAsync(http, SessionCookie.Scheme, It.IsAny<ClaimsPrincipal>(), It.IsAny<AuthenticationProperties>()))
            .Callback<HttpContext, string?, ClaimsPrincipal, AuthenticationProperties?>((_, _, p, _) => principal = p).Returns(Task.CompletedTask);
        _client.Setup(c => c.GoogleSignInAsync(IdToken, Verifier, It.IsAny<CancellationToken>()))
            .ReturnsAsync(AuthResult<AuthTokenPair>.Success(new AuthTokenPair("AT-1", "RT-1", 900, 14 * 24 * 3600)));
        _client.Setup(c => c.MeAsync("AT-1", It.IsAny<CancellationToken>()))
            .ReturnsAsync(AuthResult<AuthMe>.Success(new AuthMe(_userId, "owner@example.org", ["User", "Admin"])));

        var outcome = await Service().SignInWithGoogleAsync(http, IdToken, Verifier, "/admin", CancellationToken.None);

        outcome.ShouldBe(new SignInOutcome.Succeeded("/admin"));
        principal!.FindAll("role").Select(c => c.Value).ShouldBe(["User", "Admin"]);
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-3/S3")]
    public async Task SignInWithGoogleAsync_ThirtySignInsAtOnce_EachCallsAuthWithItsOwnProofOnly()
    {
        var seen = new System.Collections.Concurrent.ConcurrentDictionary<string, string>();
        _client.Setup(c => c.GoogleSignInAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns(async (string token, string verifier, CancellationToken _) =>
            {
                seen[token] = verifier;
                await Task.Yield();
                return Fail(401);
            });

        await Task.WhenAll(Enumerable.Range(0, 30).Select(i => Task.Run(
            () => Service().SignInWithGoogleAsync(NewHttp(), $"token-{i}", $"verifier-{i}", null, CancellationToken.None),
            TestContext.Current.CancellationToken))).WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        seen.Count.ShouldBe(30);
        seen.ShouldAllBe(pair => pair.Key.Replace("token-", string.Empty, StringComparison.Ordinal) == pair.Value.Replace("verifier-", string.Empty, StringComparison.Ordinal));
    }
}
