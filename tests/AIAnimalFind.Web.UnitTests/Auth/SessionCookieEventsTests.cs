using System.Globalization;
using System.Security.Claims;
using AIAnimalFind.Web.Auth;
using AIAnimalFind.Web.UnitTests.TestSupport;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace AIAnimalFind.Web.UnitTests.Auth;

public sealed class SessionCookieEventsTests
{
    private static readonly Guid _userId = Guid.Parse("3f2c1a5e-7a0b-4c53-9f38-5f6c7a1d2b10");
    private static readonly string[] _userRole = ["User"];

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 10, 12, 8, 0, 0, TimeSpan.Zero));
    private readonly Mock<ISessionRefreshCoordinator> _coordinator = new(MockBehavior.Strict);
    private readonly Mock<IAuthenticationService> _authentication = new();
    private readonly FakeLogger<SessionCookieEvents> _logger = new();

    private SessionCookieEvents Events(SessionOptions? options = null) =>
        new(_coordinator.Object, Options.Create(options ?? new SessionOptions()), _time, _logger);

    private (CookieValidatePrincipalContext Context, DefaultHttpContext Http) Context(
        TimeSpan accessLifetimeLeft,
        TimeSpan? sessionLeft = null,
        string[]? roles = null,
        bool withSid = true,
        bool withRefreshToken = true,
        bool withAccessToken = true,
        bool withAccessExpiry = true)
    {
        var now = _time.GetUtcNow();
        var claims = new List<Claim> { new("sub", _userId.ToString()), new("email", "anna.k@example.com") };
        if (withSid)
        {
            claims.Add(new Claim("sid", "sid-1"));
        }

        claims.AddRange((roles ?? _userRole).Select(role => new Claim("role", role)));
        var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, SessionCookie.Scheme, "email", "role"));

        var properties = new AuthenticationProperties
        {
            IsPersistent = true,
            IssuedUtc = now.AddHours(-1),
            ExpiresUtc = now + (sessionLeft ?? TimeSpan.FromDays(13)),
        };
        var tokens = new List<AuthenticationToken>();
        if (withAccessToken)
        {
            tokens.Add(new AuthenticationToken { Name = "access_token", Value = "AT-old" });
        }

        if (withAccessExpiry)
        {
            tokens.Add(new AuthenticationToken { Name = "access_token_expires_at", Value = (now + accessLifetimeLeft).ToString("o", CultureInfo.InvariantCulture) });
        }

        if (withRefreshToken)
        {
            tokens.Add(new AuthenticationToken { Name = "refresh_token", Value = "RT-old" });
        }

        properties.StoreTokens(tokens);

        var services = new ServiceCollection().AddSingleton(_authentication.Object).BuildServiceProvider();
        var http = new DefaultHttpContext { RequestServices = services };
        var scheme = new AuthenticationScheme(SessionCookie.Scheme, null, typeof(CookieAuthenticationHandler));
        var ticket = new AuthenticationTicket(principal, properties, SessionCookie.Scheme);
        return (new CookieValidatePrincipalContext(http, scheme, new CookieAuthenticationOptions(), ticket), http);
    }

    private static AuthTokenPair NewPair(int sessionSeconds = 13 * 24 * 3600) => new("AT-new", "RT-new", 900, sessionSeconds);

    private static AuthMe NewMe(params string[] roles) => new(_userId, "anna.k@example.com", roles);

    [Fact]
    [Trait("AC", "FEAT-004/US-4/S1")]
    public async Task ValidatePrincipal_AccessTokenFresh_DoesNothing()
    {
        var (context, http) = Context(TimeSpan.FromMinutes(10));

        await Events().ValidatePrincipal(context);

        context.Principal.ShouldNotBeNull();
        context.ShouldRenew.ShouldBeFalse();
        context.Properties.GetTokenValue("refresh_token").ShouldBe("RT-old");
        _coordinator.VerifyNoOtherCalls();
        _authentication.VerifyNoOtherCalls();
        http.Items.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-4/S1")]
    [Trait("AC", "FEAT-004/US-5/S5")]
    public async Task ValidatePrincipal_AccessTokenDue_RefreshesStoresTokensReplacesPrincipalAndRenews()
    {
        var (context, http) = Context(TimeSpan.FromSeconds(30));
        var originalEnd = context.Properties.ExpiresUtc!.Value;
        _coordinator.Setup(c => c.RefreshAsync("sid-1", "RT-old", http.RequestAborted))
            .ReturnsAsync(new SessionRefreshResult.Refreshed(NewPair(), NewMe("User", "Moderator")));

        await Events().ValidatePrincipal(context);

        context.ShouldRenew.ShouldBeTrue();
        context.Properties.GetTokenValue("access_token").ShouldBe("AT-new");
        context.Properties.GetTokenValue("refresh_token").ShouldBe("RT-new");
        DateTimeOffset.Parse(context.Properties.GetTokenValue("access_token_expires_at")!, CultureInfo.InvariantCulture).ShouldBe(_time.GetUtcNow().AddSeconds(900));
        context.Principal!.FindAll("role").Select(c => c.Value).ShouldBe(["User", "Moderator"]);
        context.Principal.FindFirst("sid")!.Value.ShouldBe("sid-1");
        context.Properties.IssuedUtc.ShouldBe(_time.GetUtcNow());
        context.Properties.ExpiresUtc.ShouldBe(originalEnd);
        _logger.Collector.GetSnapshot().ShouldContain(r => r.Id.Id == 7201 && r.Level == LogLevel.Debug && r.Message.Contains("sid-1", StringComparison.Ordinal));
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-6/S5")]
    [Trait("AC", "FEAT-004/US-5/S5")]
    public async Task ValidatePrincipal_AdminRoleRevoked_TheRoleIsGoneAfterTheNextRefreshNotBefore()
    {
        // Before the refresh the cookie still says Admin: the placeholder holds no data, and Auth checks the current roles on every API call.
        var (before, _) = Context(TimeSpan.FromMinutes(10), roles: ["User", "Admin"]);
        await Events().ValidatePrincipal(before);
        before.Principal!.IsInRole("Admin").ShouldBeTrue();
        _coordinator.VerifyNoOtherCalls();

        var (due, _) = Context(TimeSpan.FromSeconds(30), roles: ["User", "Admin"]);
        _coordinator.Setup(c => c.RefreshAsync("sid-1", "RT-old", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SessionRefreshResult.Refreshed(NewPair(), NewMe("User")));

        await Events().ValidatePrincipal(due);

        due.Principal!.IsInRole("Admin").ShouldBeFalse();
        due.Principal.FindAll("role").Select(c => c.Value).ShouldBe(["User"]);
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-4/S1")]
    public async Task ValidatePrincipal_AccessTokenExactlyAtTheThreshold_IsRefreshed()
    {
        var (context, _) = Context(TimeSpan.FromMinutes(1));
        _coordinator.Setup(c => c.RefreshAsync("sid-1", "RT-old", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SessionRefreshResult.Refreshed(NewPair(), NewMe("User")));

        await Events().ValidatePrincipal(context);

        context.ShouldRenew.ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-4/S1")]
    public async Task ValidatePrincipal_ThresholdFromOptions_IsUsed()
    {
        var (context, _) = Context(TimeSpan.FromMinutes(4));
        _coordinator.Setup(c => c.RefreshAsync("sid-1", "RT-old", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SessionRefreshResult.Refreshed(NewPair(), NewMe("User")));

        await Events(new SessionOptions { RefreshBeforeExpiry = TimeSpan.FromMinutes(5) }).ValidatePrincipal(context);

        context.ShouldRenew.ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-4/S1")]
    public async Task ValidatePrincipal_AccessTokenAlreadyExpired_IsRefreshed()
    {
        var (context, _) = Context(TimeSpan.FromMinutes(-20));
        _coordinator.Setup(c => c.RefreshAsync("sid-1", "RT-old", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SessionRefreshResult.Refreshed(NewPair(), NewMe("User")));

        await Events().ValidatePrincipal(context);

        context.ShouldRenew.ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-4/S5")]
    [Trait("AC", "FEAT-004/US-5/S6")]
    public async Task ValidatePrincipal_MeUnavailable_StoresTheNewTokensAndKeepsTheOldClaims()
    {
        var (context, _) = Context(TimeSpan.FromSeconds(30), roles: ["User", "Admin"]);
        _coordinator.Setup(c => c.RefreshAsync("sid-1", "RT-old", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SessionRefreshResult.Refreshed(NewPair(), null));

        await Events().ValidatePrincipal(context);

        context.ShouldRenew.ShouldBeTrue();
        context.Properties.GetTokenValue("refresh_token").ShouldBe("RT-new");
        context.Principal!.FindAll("role").Select(c => c.Value).ShouldBe(["User", "Admin"]);
        context.Principal.FindFirst("email")!.Value.ShouldBe("anna.k@example.com");
    }

    [Theory]
    [Trait("AC", "FEAT-004/US-4/S3")]
    [Trait("AC", "FEAT-004/US-5/S6")]
    [InlineData("refresh-401")]
    [InlineData("me-401")]
    [InlineData("refresh-rejected")]
    public async Task ValidatePrincipal_Ended_RejectsSignsOutMarksTheRequestAndLogs7202(string cause)
    {
        var (context, http) = Context(TimeSpan.FromSeconds(30));
        _coordinator.Setup(c => c.RefreshAsync("sid-1", "RT-old", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SessionRefreshResult.Ended(cause));

        await Events().ValidatePrincipal(context);

        context.Principal.ShouldBeNull();
        context.ShouldRenew.ShouldBeFalse();
        http.Items.ShouldContainKey(SessionCookie.SessionEndedItemKey);
        _authentication.Verify(a => a.SignOutAsync(http, SessionCookie.Scheme, null), Times.Once);
        var record = _logger.Collector.GetSnapshot().Single(r => r.Id.Id == 7202);
        record.Level.ShouldBe(LogLevel.Information);
        record.Message.ShouldContain(cause);
        record.Message.ShouldContain("sid-1");
    }

    [Theory]
    [Trait("AC", "FEAT-004/US-4/S5")]
    [InlineData("unavailable")]
    [InlineData("backoff")]
    [InlineData("rejected")]
    public async Task ValidatePrincipal_Deferred_KeepsTheSessionAndLogs7203(string reason)
    {
        var (context, http) = Context(TimeSpan.FromSeconds(30));
        _coordinator.Setup(c => c.RefreshAsync("sid-1", "RT-old", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SessionRefreshResult.Deferred(reason));

        await Events().ValidatePrincipal(context);

        context.Principal.ShouldNotBeNull();
        context.ShouldRenew.ShouldBeFalse();
        context.Properties.GetTokenValue("refresh_token").ShouldBe("RT-old");
        http.Items.ShouldBeEmpty();
        _authentication.VerifyNoOtherCalls();
        var record = _logger.Collector.GetSnapshot().Single(r => r.Id.Id == 7203);
        record.Level.ShouldBe(LogLevel.Warning);
        record.Message.ShouldContain(reason);
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-4/S1")]
    public async Task ValidatePrincipal_RequestAbortedWhileWaiting_ReturnsQuietlyAndKeepsTheTicket()
    {
        var (context, http) = Context(TimeSpan.FromSeconds(30));
        using var aborted = new CancellationTokenSource();
        http.RequestAborted = aborted.Token;
        _coordinator.Setup(c => c.RefreshAsync("sid-1", "RT-old", It.IsAny<CancellationToken>()))
            .Returns(async () =>
            {
                await aborted.CancelAsync();
                throw new OperationCanceledException(aborted.Token);
            });

        await Events().ValidatePrincipal(context);

        context.Principal.ShouldNotBeNull();
        context.ShouldRenew.ShouldBeFalse();
        _logger.Collector.GetSnapshot().ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-4/S1")]
    public async Task ValidatePrincipal_NullCoordinatorResult_Throws()
    {
        var (context, _) = Context(TimeSpan.FromSeconds(30));
        _coordinator.Setup(c => c.RefreshAsync("sid-1", "RT-old", It.IsAny<CancellationToken>())).ReturnsAsync((SessionRefreshResult)null!);

        await Should.ThrowAsync<InvalidOperationException>(async () => await Events().ValidatePrincipal(context));
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-4/S1")]
    public async Task ValidatePrincipal_StaticAssetEndpoint_NeverRefreshesAndLogsNothing()
    {
        var (context, http) = Context(TimeSpan.FromSeconds(30));
        var descriptor = (Microsoft.AspNetCore.StaticAssets.StaticAssetDescriptor)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(Microsoft.AspNetCore.StaticAssets.StaticAssetDescriptor));
        http.SetEndpoint(new Microsoft.AspNetCore.Http.Endpoint(_ => Task.CompletedTask, new Microsoft.AspNetCore.Http.EndpointMetadataCollection(descriptor), "asset"));

        await Events().ValidatePrincipal(context);

        context.Principal.ShouldNotBeNull();
        context.ShouldRenew.ShouldBeFalse();
        _coordinator.VerifyNoOtherCalls();
        _logger.Collector.GetSnapshot().ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-4/S2")]
    public async Task ValidatePrincipal_PastTheAbsoluteEnd_IsRejectedWithoutCallingAuth()
    {
        var (context, http) = Context(TimeSpan.FromSeconds(30), sessionLeft: TimeSpan.Zero);

        await Events().ValidatePrincipal(context);

        context.Principal.ShouldBeNull();
        _coordinator.VerifyNoOtherCalls();
        _authentication.Verify(a => a.SignOutAsync(http, SessionCookie.Scheme, null), Times.Once);
    }

    [Theory]
    [Trait("AC", "FEAT-004/US-4/S2")]
    [InlineData(false, true, true, true)]
    [InlineData(true, false, true, true)]
    [InlineData(true, true, false, true)]
    [InlineData(true, true, true, false)]
    public async Task ValidatePrincipal_MissingSessionIdOrTokens_IsRejected(bool sid, bool refresh, bool access, bool expiry)
    {
        var (context, http) = Context(TimeSpan.FromSeconds(30), withSid: sid, withRefreshToken: refresh, withAccessToken: access, withAccessExpiry: expiry);

        await Events().ValidatePrincipal(context);

        context.Principal.ShouldBeNull();
        _coordinator.VerifyNoOtherCalls();
        _authentication.Verify(a => a.SignOutAsync(http, SessionCookie.Scheme, null), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-4/S2")]
    public async Task ValidatePrincipal_UnparsableAccessExpiry_IsRejected()
    {
        var (context, _) = Context(TimeSpan.FromSeconds(30));
        context.Properties.UpdateTokenValue("access_token_expires_at", "not a date");

        await Events().ValidatePrincipal(context);

        context.Principal.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-4/S2")]
    public async Task ValidatePrincipal_AuthReportsALongerSession_NeverExtendsTheAbsoluteEnd()
    {
        var (context, _) = Context(TimeSpan.FromSeconds(30), sessionLeft: TimeSpan.FromDays(1));
        var originalEnd = context.Properties.ExpiresUtc!.Value;
        _coordinator.Setup(c => c.RefreshAsync("sid-1", "RT-old", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SessionRefreshResult.Refreshed(NewPair(sessionSeconds: 30 * 24 * 3600), NewMe("User")));

        await Events().ValidatePrincipal(context);

        context.Properties.ExpiresUtc.ShouldBe(originalEnd);
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-4/S2")]
    public async Task ValidatePrincipal_AuthReportsAShorterSession_TheEndMovesEarlier()
    {
        var (context, _) = Context(TimeSpan.FromSeconds(30), sessionLeft: TimeSpan.FromDays(1));
        _coordinator.Setup(c => c.RefreshAsync("sid-1", "RT-old", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SessionRefreshResult.Refreshed(NewPair(sessionSeconds: 3600), NewMe("User")));

        await Events().ValidatePrincipal(context);

        context.Properties.ExpiresUtc.ShouldBe(_time.GetUtcNow().AddHours(1));
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-8/S5")]
    public async Task ValidatePrincipal_Logs_NeverContainATokenOrAnEmail()
    {
        var (refreshed, _) = Context(TimeSpan.FromSeconds(30));
        var (ended, _) = Context(TimeSpan.FromSeconds(30));
        var (deferred, _) = Context(TimeSpan.FromSeconds(30));
        _coordinator.SetupSequence(c => c.RefreshAsync("sid-1", "RT-old", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SessionRefreshResult.Refreshed(NewPair(), NewMe("User")))
            .ReturnsAsync(new SessionRefreshResult.Ended("refresh-401"))
            .ReturnsAsync(new SessionRefreshResult.Deferred("unavailable"));
        var events = Events();

        await events.ValidatePrincipal(refreshed);
        await events.ValidatePrincipal(ended);
        await events.ValidatePrincipal(deferred);

        var messages = _logger.Collector.GetSnapshot().Select(r => r.Message).ToList();
        messages.Count.ShouldBe(3);
        messages.ShouldAllBe(m => !m.Contains("AT-", StringComparison.Ordinal) && !m.Contains("RT-", StringComparison.Ordinal) && !m.Contains("anna", StringComparison.Ordinal));
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-8/S2")]
    public async Task RealCookieHandler_RefreshOnDay13_KeepsTheDay14Expiry()
    {
        var coordinator = new Mock<ISessionRefreshCoordinator>(MockBehavior.Strict);
        using var host = SessionCookieHost.Create(services => services.AddSingleton(coordinator.Object));
        var factory = host.Services.GetRequiredService<SessionTicketFactory>();
        var signedInAt = host.Time.GetUtcNow();
        var tokens = new AuthTokenPair("AT-1", "RT-1", 900, 14 * 24 * 3600);
        var signIn = host.NewContext();
        await SessionCookieHost.SignInAsync(signIn, factory.Create(tokens, new AuthMe(_userId, "anna.k@example.com", _userRole), factory.AbsoluteEnd(tokens)));
        var firstCookies = SessionCookieHost.CookiePairs(signIn);

        host.Time.Advance(TimeSpan.FromDays(13));
        var remaining = (int)(signedInAt.AddDays(14) - host.Time.GetUtcNow()).TotalSeconds;
        coordinator.Setup(c => c.RefreshAsync(It.IsAny<string>(), "RT-1", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SessionRefreshResult.Refreshed(new AuthTokenPair("AT-2", "RT-2", 900, remaining), new AuthMe(_userId, "anna.k@example.com", ["User", "Admin"])));
        var request = host.NewContext(cookies: firstCookies);
        var response = RecordingResponseFeature.Install(request);

        var result = await request.AuthenticateAsync(SessionCookie.Scheme);
        await response.FireOnStartingAsync();

        result.Succeeded.ShouldBeTrue();
        result.Principal!.IsInRole("Admin").ShouldBeTrue();
        var renewed = request.Response.Headers.SetCookie.Select(h => h!).ToList();
        renewed.ShouldNotBeEmpty();
        var expires = renewed[0].Split(';').Select(p => p.Trim()).Single(p => p.StartsWith("expires=", StringComparison.OrdinalIgnoreCase))["expires=".Length..];
        var expected = signedInAt.AddDays(14);
        DateTimeOffset.Parse(expires, CultureInfo.InvariantCulture).ShouldBe(new DateTimeOffset(expected.Ticks - (expected.Ticks % TimeSpan.TicksPerSecond), TimeSpan.Zero));

        // The renewed cookie works with the new tokens and still ends on day 14.
        var next = host.NewContext(cookies: SessionCookieHost.CookiePairs(request));
        var again = await next.AuthenticateAsync(SessionCookie.Scheme);
        again.Properties!.GetTokenValue("refresh_token").ShouldBe("RT-2");
        again.Properties!.ExpiresUtc!.Value.ShouldBeLessThanOrEqualTo(signedInAt.AddDays(14));
        host.Time.Advance(TimeSpan.FromDays(1) + TimeSpan.FromSeconds(2));
        (await host.NewContext(cookies: SessionCookieHost.CookiePairs(request)).AuthenticateAsync(SessionCookie.Scheme)).Succeeded.ShouldBeFalse();
    }
}
