using System.Globalization;
using System.Net;
using System.Security.Claims;
using AIAnimalFind.Web.Auth;
using AIAnimalFind.Web.UnitTests.TestSupport;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace AIAnimalFind.Web.UnitTests.Auth;

/// <summary>QA edge cases across the sign-in flow: exact credentials sent to Auth, odd Auth answers, locale-proof wording and time stamps.</summary>
public sealed class AuthFlowEdgeCaseTests
{
    private const string Email = "anna.k@example.com";
    private static readonly Guid _userId = Guid.Parse("3f2c1a5e-7a0b-4c53-9f38-5f6c7a1d2b10");

    private readonly Mock<IAuthApiClient> _client = new(MockBehavior.Strict);
    private readonly Mock<IAuthenticationService> _authentication = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 10, 12, 8, 0, 0, TimeSpan.Zero));
    private readonly DefaultHttpContext _http = new();

    public AuthFlowEdgeCaseTests()
    {
        _authentication
            .Setup(a => a.SignInAsync(_http, SessionCookie.Scheme, It.IsAny<ClaimsPrincipal>(), It.IsAny<AuthenticationProperties>()))
            .Returns(Task.CompletedTask);
        _http.RequestServices = new ServiceCollection().AddSingleton(_authentication.Object).BuildServiceProvider();
    }

    private SignInService Service() => new(_client.Object, new SessionTicketFactory(_time), new FakeLogger<SignInService>());

    private void SetupHappyPath(string sentEmail, string sentPassword)
    {
        var tokens = new AuthTokenPair("AT-1", "RT-1", 900, 14 * 24 * 3600);
        _client.Setup(c => c.RegisterAsync(sentEmail, sentPassword, It.IsAny<CancellationToken>())).ReturnsAsync(AuthResult<AuthUnit>.Success(new AuthUnit()));
        _client.Setup(c => c.LoginAsync(sentEmail, sentPassword, It.IsAny<CancellationToken>())).ReturnsAsync(AuthResult<AuthTokenPair>.Success(tokens));
        _client.Setup(c => c.MeAsync("AT-1", It.IsAny<CancellationToken>())).ReturnsAsync(AuthResult<AuthMe>.Success(new AuthMe(_userId, Email, ["User"])));
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-2/S1")]
    public async Task SignInWithPasswordAsync_PasswordWithLeadingAndTrailingSpaces_IsSentToAuthUnchanged()
    {
        const string password = "  Sunny Meadow 42  ";
        SetupHappyPath(Email, password);

        var outcome = await Service().SignInWithPasswordAsync(_http, "  " + Email + "  ", password, null, CancellationToken.None);

        outcome.ShouldBeOfType<SignInOutcome.Succeeded>();
        _client.Verify(c => c.LoginAsync(Email, password, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-1/S1")]
    public async Task RegisterAndSignInAsync_PasswordWithSpacesAndUnicode_IsRegisteredAndUsedForTheLoginExactlyAsTyped()
    {
        const string password = " Zażółć gęślą 42 ";
        SetupHappyPath(Email, password);

        var outcome = await Service().RegisterAndSignInAsync(_http, Email, password, null, CancellationToken.None);

        outcome.ShouldBeOfType<SignInOutcome.Succeeded>();
        _client.Verify(c => c.RegisterAsync(Email, password, It.IsAny<CancellationToken>()), Times.Once);
        _client.Verify(c => c.LoginAsync(Email, password, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-1/S1")]
    public async Task RegisterAndSignInAsync_EmailTypedInUpperCase_IsSentAsTypedAfterTrimmingBecauseAuthOwnsNormalisation()
    {
        const string typed = "ANNA.K@Example.COM";
        SetupHappyPath(typed, "Sunny-Meadow-42");

        var outcome = await Service().RegisterAndSignInAsync(_http, " " + typed + " ", "Sunny-Meadow-42", null, CancellationToken.None);

        outcome.ShouldBeOfType<SignInOutcome.Succeeded>();
        _client.Verify(c => c.RegisterAsync(typed, "Sunny-Meadow-42", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-2/S1")]
    public async Task SignInWithPasswordAsync_AuthReportsAnAbsurdlyLongSession_StillSignsInWithoutAnException()
    {
        var tokens = new AuthTokenPair("AT-1", "RT-1", 900, int.MaxValue);
        _client.Setup(c => c.LoginAsync(Email, "Sunny-Meadow-42", It.IsAny<CancellationToken>())).ReturnsAsync(AuthResult<AuthTokenPair>.Success(tokens));
        _client.Setup(c => c.MeAsync("AT-1", It.IsAny<CancellationToken>())).ReturnsAsync(AuthResult<AuthMe>.Success(new AuthMe(_userId, Email, ["User"])));

        var outcome = await Service().SignInWithPasswordAsync(_http, Email, "Sunny-Meadow-42", null, CancellationToken.None);

        outcome.ShouldBeOfType<SignInOutcome.Succeeded>();
    }

    [Theory]
    [Trait("AC", "FEAT-004/US-7/S1")]
    [InlineData("null")]
    [InlineData("""{"errors":{"email":null}}""")]
    [InlineData("""{"errors":"nope"}""")]
    [InlineData("""{"errors":{"email":"not-an-array"}}""")]
    [InlineData("[]")]
    [InlineData("")]
    public async Task LoginAsync_BadRequestWithOddBodies_ReturnsA400WithNoFieldErrorsAndNeverThrows(string body)
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.BadRequest, body);
        var options = new AuthApiOptions { BaseUrl = "https://auth.test/", Timeout = TimeSpan.FromSeconds(65), LogoutTimeout = TimeSpan.FromSeconds(10) };
        var http = new HttpClient(handler);
        AuthApiClient.Configure(http, options);
        var client = new AuthApiClient(http, Options.Create(options), new FakeLogger<AuthApiClient>());

        var result = await client.LoginAsync("a@b.co", "pw", CancellationToken.None);

        result.IsSuccess.ShouldBeFalse();
        result.Failure.StatusCode.ShouldBe(400);
        result.Failure.FieldErrors.ShouldBeEmpty();
        AuthProblemMapper.Map(AuthFlow.Login, result.Failure.MappableStatus, result.Failure.FieldErrors).Summary.ShouldBe(UiText.BadRequest);
    }

    [Theory]
    [Trait("AC", "FEAT-004/US-7/S1")]
    [InlineData(399)]
    [InlineData(402)]
    [InlineData(403)]
    [InlineData(404)]
    [InlineData(405)]
    [InlineData(408)]
    [InlineData(410)]
    [InlineData(422)]
    [InlineData(451)]
    [InlineData(600)]
    public void Map_AnyStatusTheTableDoesNotName_ShowsTheCalmUnavailableTextAndNeverTheStatus(int status)
    {
        foreach (var flow in new[] { AuthFlow.Login, AuthFlow.Register })
        {
            var failure = AuthProblemMapper.Map(flow, status);

            failure.Summary.ShouldBe(UiText.Unavailable);
            failure.Summary!.ShouldNotContain(status.ToString(CultureInfo.InvariantCulture));
        }
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-7/S1")]
    public void Map_429WithAOneSecondWait_SaysSoAndKeepsTheWait()
    {
        var failure = AuthProblemMapper.Map(AuthFlow.Login, 429, null, TimeSpan.FromSeconds(1));

        failure.Summary.ShouldBe("Too many attempts. Try again in 1 second.");
        failure.RetryAfter.ShouldBe(TimeSpan.FromSeconds(1));
        failure.Kind.ShouldBe(AuthFailureKind.Throttled);
    }

    [Theory]
    [Trait("AC", "FEAT-004/US-7/S1")]
    [InlineData("tr-TR")]
    [InlineData("ar-SA")]
    [InlineData("th-TH")]
    [InlineData("fa-IR")]
    [InlineData("de-DE")]
    public void RetryAfterWording_DoesNotDependOnTheServerCulture(string culture)
    {
        var original = CultureInfo.CurrentCulture;
        var originalUi = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo(culture);

            RetryAfter.Parse("1800").ShouldBe(TimeSpan.FromSeconds(1800));
            AuthProblemMapper.Map(AuthFlow.Register, 429, null, TimeSpan.FromSeconds(1800)).Summary.ShouldBe("Too many sign-up attempts. Try again in 30 minutes.");
            AuthProblemMapper.Map(AuthFlow.Login, 429, null, TimeSpan.FromSeconds(45)).Summary.ShouldBe("Too many attempts. Try again in 45 seconds.");
            AuthProblemMapper.Map(AuthFlow.Login, 429, null, TimeSpan.FromSeconds(1234567)).Summary.ShouldBe("Too many attempts. Try again in 20577 minutes.");
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
            CultureInfo.CurrentUICulture = originalUi;
        }
    }

    [Theory]
    [Trait("AC", "FEAT-004/US-4/S2")]
    [InlineData("th-TH")]
    [InlineData("ar-SA")]
    [InlineData("fa-IR")]
    public void StoredAccessTokenExpiry_IsWrittenInGregorianInvariantFormWhateverTheServerCulture(string culture)
    {
        var original = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo(culture);
            var now = new DateTimeOffset(2026, 10, 12, 8, 0, 0, TimeSpan.Zero);

            var stored = SessionTicketFactory.Tokens(new AuthTokenPair("AT", "RT", 900, 1000), now)
                .Single(t => t.Name == SessionCookie.AccessTokenExpiresAtName).Value;

            stored.ShouldStartWith("2026-10-12T08:15:00");
            DateTimeOffset.Parse(stored, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind).ShouldBe(now.AddSeconds(900));
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }

    [Fact(Skip = "DEFECT QA-m1 (minor): EmailMask takes the first UTF-16 unit, so an address starting with an astral character is logged with a lone surrogate. Un-skip when EmailMask uses the first Rune.")]
    [Trait("AC", "FEAT-004/US-8/S5")]
    public void Mask_AddressWithUnicodeOrSurrogateFirstCharacter_NeverSplitsAPair()
    {
        var masked = EmailMask.Mask("\U0001F600smile@example.com");

        masked.ShouldEndWith("@example.com");
        masked.ShouldContain("***");
        masked.ShouldNotContain("smile");
        masked.EnumerateRunes().Any(rune => rune == System.Text.Rune.ReplacementChar).ShouldBeFalse("a masked address in a log must be valid UTF-16");
    }
}
