using System.Net;
using System.Security.Claims;
using AIAnimalFind.Web.Auth;
using AIAnimalFind.Web.UnitTests.TestSupport;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace AIAnimalFind.Web.UnitTests.Security;

/// <summary>
/// Runs every flow that logs (sign-in, registration, refresh, session end, sign-out, Auth failures) against one shared log sink and
/// asserts that nothing sensitive reaches it, in the message or in any structured value (US-8/S5).
/// </summary>
public sealed class LogHygieneTests : IDisposable
{
    private const string Email = "anna.k@example.com";
    private const string Password = "Sunny-Meadow-42";
    private const string WrongPassword = "Wrong-Password-77";
    private const string AccessToken = "eyJhbGciOiJSUzI1NiJ9.AT-payload.signature";
    private const string RefreshToken = "RT-very-secret-refresh-token-value";
    private const string NewAccessToken = "eyJhbGciOiJSUzI1NiJ9.NEW-payload.signature";
    private const string NewRefreshToken = "RT-new-very-secret-refresh-token-value";

    private static readonly Guid _userId = Guid.Parse("3f2c1a5e-7a0b-4c53-9f38-5f6c7a1d2b10");
    private static readonly string[] _userRole = ["User"];

    private readonly FakeLoggerProvider _logs = new();
    private readonly LoggerFactory _factory;
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 10, 12, 8, 0, 0, TimeSpan.Zero));

    public LogHygieneTests()
    {
        _factory = new LoggerFactory([_logs]);
    }

    public void Dispose()
    {
        _factory.Dispose();
        _logs.Dispose();
    }

    private static AuthTokenPair Pair() => new(AccessToken, RefreshToken, 900, 14 * 24 * 3600);

    private static AuthMe Me() => new(_userId, Email, _userRole);

    private static AuthResult<T> Fail<T>(int status, string? traceId = null) =>
        AuthResult<T>.Failed(new AuthCallFailure(status, AuthCallFailure.NoFieldErrors, null, traceId, null));

    private async Task RunSignInFlowsAsync()
    {
        var client = new Mock<IAuthApiClient>();
        var authentication = new Mock<IAuthenticationService>();
        var http = new DefaultHttpContext
        {
            RequestServices = new ServiceCollection().AddSingleton(authentication.Object).BuildServiceProvider(),
        };
        var service = new SignInService(client.Object, new SessionTicketFactory(_time), _factory.CreateLogger<SignInService>());

        client.Setup(c => c.LoginAsync(Email, Password, It.IsAny<CancellationToken>())).ReturnsAsync(AuthResult<AuthTokenPair>.Success(Pair()));
        client.Setup(c => c.LoginAsync(Email, WrongPassword, It.IsAny<CancellationToken>())).ReturnsAsync(Fail<AuthTokenPair>(401, "trace-401"));
        client.Setup(c => c.MeAsync(AccessToken, It.IsAny<CancellationToken>())).ReturnsAsync(AuthResult<AuthMe>.Success(Me()));
        client.Setup(c => c.RegisterAsync(Email, Password, It.IsAny<CancellationToken>())).ReturnsAsync(AuthResult<AuthUnit>.Success(new AuthUnit()));

        await service.SignInWithPasswordAsync(http, Email, Password, null, CancellationToken.None);
        await service.SignInWithPasswordAsync(http, Email, WrongPassword, null, CancellationToken.None);
        await service.SignInWithPasswordAsync(http, string.Empty, Password, null, CancellationToken.None);
        await service.RegisterAndSignInAsync(http, Email, Password, null, CancellationToken.None);

        client.Setup(c => c.LoginAsync(Email, Password, It.IsAny<CancellationToken>())).ReturnsAsync(Fail<AuthTokenPair>(429, "trace-429"));
        await service.RegisterAndSignInAsync(http, Email, Password, null, CancellationToken.None);
    }

    private async Task RunRefreshFlowsAsync()
    {
        var coordinator = new Mock<ISessionRefreshCoordinator>();
        var events = new SessionCookieEvents(coordinator.Object, Options.Create(new SessionOptions()), _time, _factory.CreateLogger<SessionCookieEvents>());
        var authentication = new Mock<IAuthenticationService>();

        coordinator.SetupSequence(c => c.RefreshAsync("sid-1", RefreshToken, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SessionRefreshResult.Refreshed(new AuthTokenPair(NewAccessToken, NewRefreshToken, 900, 1000), Me()))
            .ReturnsAsync(new SessionRefreshResult.Ended("refresh-401"))
            .ReturnsAsync(new SessionRefreshResult.Deferred("unavailable"));

        for (var i = 0; i < 3; i++)
        {
            var claims = new List<Claim> { new("sub", _userId.ToString()), new("email", Email), new("sid", "sid-1"), new("role", "User") };
            var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, SessionCookie.Scheme, "email", "role"));
            var properties = new AuthenticationProperties { ExpiresUtc = _time.GetUtcNow().AddDays(5) };
            properties.StoreTokens([
                new AuthenticationToken { Name = "access_token", Value = AccessToken },
                new AuthenticationToken { Name = "access_token_expires_at", Value = _time.GetUtcNow().AddSeconds(10).ToString("o", System.Globalization.CultureInfo.InvariantCulture) },
                new AuthenticationToken { Name = "refresh_token", Value = RefreshToken },
            ]);
            var http = new DefaultHttpContext { RequestServices = new ServiceCollection().AddSingleton(authentication.Object).BuildServiceProvider() };
            var context = new CookieValidatePrincipalContext(
                http,
                new AuthenticationScheme(SessionCookie.Scheme, null, typeof(CookieAuthenticationHandler)),
                new CookieAuthenticationOptions(),
                new AuthenticationTicket(principal, properties, SessionCookie.Scheme));

            await events.ValidatePrincipal(context);
        }
    }

    private async Task RunSignOutFlowsAsync()
    {
        var authentication = new Mock<IAuthenticationService>();
        var antiforgery = new Mock<IAntiforgery>();
        var client = new Mock<IAuthApiClient>();
        client.SetupSequence(c => c.LogoutAsync(AccessToken, RefreshToken, It.IsAny<CancellationToken>()))
            .ReturnsAsync(AuthResult<AuthUnit>.Success(new AuthUnit()))
            .ReturnsAsync(AuthResult<AuthUnit>.Failed(AuthCallFailure.Unavailable(AuthUnavailableReason.Timeout)));

        for (var i = 0; i < 2; i++)
        {
            var principal = new ClaimsPrincipal(new ClaimsIdentity([new Claim("sid", "sid-1"), new Claim("email", Email)], SessionCookie.Scheme));
            var properties = new AuthenticationProperties();
            properties.StoreTokens([
                new AuthenticationToken { Name = "access_token", Value = AccessToken },
                new AuthenticationToken { Name = "refresh_token", Value = RefreshToken },
            ]);
            var http = new DefaultHttpContext { User = principal, RequestServices = new ServiceCollection().AddSingleton(authentication.Object).BuildServiceProvider() };
            authentication.Setup(a => a.AuthenticateAsync(http, SessionCookie.Scheme))
                .ReturnsAsync(AuthenticateResult.Success(new AuthenticationTicket(principal, properties, SessionCookie.Scheme)));

            await SignOutEndpoint.HandleAsync(http, antiforgery.Object, client.Object, _factory);
        }
    }

    private async Task RunAuthClientFailuresAsync()
    {
        const string body = """{"detail":"SQL error at password Sunny-Meadow-42","traceId":"trace-500","token":"eyJhbGciOiJSUzI1NiJ9.LEAK.sig"}""";
        foreach (var status in new[] { HttpStatusCode.InternalServerError, HttpStatusCode.Forbidden })
        {
            var handler = StubHttpMessageHandler.Responding(status, body);
            var options = new AuthApiOptions { BaseUrl = "https://auth.test/" };
            var http = new HttpClient(handler);
            AuthApiClient.Configure(http, options);
            var client = new AuthApiClient(http, Options.Create(options), _factory.CreateLogger<AuthApiClient>());

            await client.LoginAsync(Email, Password, CancellationToken.None);
            await client.RefreshAsync(RefreshToken, CancellationToken.None);
            await client.MeAsync(AccessToken, CancellationToken.None);
            http.Dispose();
        }
    }

    private static IEnumerable<string> Texts(FakeLogRecord record)
    {
        yield return record.Message;
        foreach (var pair in record.StructuredState ?? [])
        {
            yield return pair.Key;
            yield return pair.Value ?? string.Empty;
        }

        if (record.Exception is not null)
        {
            yield return record.Exception.ToString();
        }
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-8/S5")]
    [Trait("AC", "FEAT-004/US-7/S2")]
    public async Task AllFlows_LogNoPasswordTokenOrFullEmail()
    {
        await RunSignInFlowsAsync();
        await RunRefreshFlowsAsync();
        await RunSignOutFlowsAsync();
        await RunAuthClientFailuresAsync();

        var records = _logs.Collector.GetSnapshot().Where(r => r.Category?.StartsWith("AIAnimalFind.Web", StringComparison.Ordinal) == true).ToList();
        records.ShouldNotBeEmpty();
        var everything = string.Join('\n', records.SelectMany(Texts));

        everything.ShouldNotContain(Password);
        everything.ShouldNotContain(WrongPassword);
        everything.ShouldNotContain("eyJ");
        everything.ShouldNotContain(AccessToken);
        everything.ShouldNotContain(RefreshToken);
        everything.ShouldNotContain(NewAccessToken);
        everything.ShouldNotContain(NewRefreshToken);
        everything.ShouldNotContain("secret");
        everything.ShouldNotContain("LEAK");
        everything.ShouldNotContain("SQL error");
        everything.ShouldNotContain(Email);
        everything.ShouldNotContain(_userId.ToString());
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-8/S5")]
    public async Task AllFlows_UseOnlyTheDocumentedEventIdsAndMaskTheEmail()
    {
        await RunSignInFlowsAsync();
        await RunRefreshFlowsAsync();
        await RunSignOutFlowsAsync();
        await RunAuthClientFailuresAsync();

        var records = _logs.Collector.GetSnapshot().Where(r => r.Category?.StartsWith("AIAnimalFind.Web", StringComparison.Ordinal) == true).ToList();

        records.Select(r => r.Id.Id).Distinct().Order().ShouldBe([7101, 7102, 7103, 7201, 7202, 7203, 7301, 7401]);
        records.Where(r => r.Message.Contains('@', StringComparison.Ordinal)).ShouldAllBe(r => r.Message.Contains("a***@example.com", StringComparison.Ordinal));
    }
}
