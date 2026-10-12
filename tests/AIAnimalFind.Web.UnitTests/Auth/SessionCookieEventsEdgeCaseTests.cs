using System.Globalization;
using System.Security.Claims;
using AIAnimalFind.Web.Auth;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace AIAnimalFind.Web.UnitTests.Auth;

/// <summary>QA edge cases for the refresh decision inside the HTTP pipeline: failures that are not a closed tab, time stamps with offsets, a laptop that slept.</summary>
public sealed class SessionCookieEventsEdgeCaseTests
{
    private static readonly Guid _userId = Guid.Parse("3f2c1a5e-7a0b-4c53-9f38-5f6c7a1d2b10");

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 10, 12, 8, 0, 0, TimeSpan.Zero));
    private readonly Mock<ISessionRefreshCoordinator> _coordinator = new(MockBehavior.Strict);
    private readonly Mock<IAuthenticationService> _authentication = new();

    private SessionCookieEvents Events(SessionOptions? options = null) =>
        new(_coordinator.Object, Options.Create(options ?? new SessionOptions()), _time, new FakeLogger<SessionCookieEvents>());

    private CookieValidatePrincipalContext Context(string accessExpiresAt, TimeSpan? sessionLeft = null)
    {
        var now = _time.GetUtcNow();
        var claims = new List<Claim> { new("sub", _userId.ToString()), new("email", "anna.k@example.com"), new("sid", "sid-1"), new("role", "User") };
        var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, SessionCookie.Scheme, "email", "role"));
        var properties = new AuthenticationProperties
        {
            IsPersistent = true,
            IssuedUtc = now.AddHours(-1),
            ExpiresUtc = now + (sessionLeft ?? TimeSpan.FromDays(13)),
        };
        properties.StoreTokens(
        [
            new AuthenticationToken { Name = "access_token", Value = "AT-old" },
            new AuthenticationToken { Name = "access_token_expires_at", Value = accessExpiresAt },
            new AuthenticationToken { Name = "refresh_token", Value = "RT-old" },
        ]);

        var services = new ServiceCollection().AddSingleton(_authentication.Object).BuildServiceProvider();
        var http = new DefaultHttpContext { RequestServices = services };
        var scheme = new AuthenticationScheme(SessionCookie.Scheme, null, typeof(CookieAuthenticationHandler));
        return new CookieValidatePrincipalContext(http, scheme, new CookieAuthenticationOptions(), new AuthenticationTicket(principal, properties, SessionCookie.Scheme));
    }

    private string In(TimeSpan span) => (_time.GetUtcNow() + span).ToString("o", CultureInfo.InvariantCulture);

    [Fact]
    [Trait("AC", "FEAT-004/US-4/S5")]
    public async Task ValidatePrincipal_CancellationThatIsNotTheBrowserLeaving_IsNotSwallowed()
    {
        var context = Context(In(TimeSpan.FromSeconds(10)));
        _coordinator.Setup(c => c.RefreshAsync("sid-1", "RT-old", It.IsAny<CancellationToken>())).ThrowsAsync(new OperationCanceledException());

        await Should.ThrowAsync<OperationCanceledException>(() => Events().ValidatePrincipal(context));
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-4/S1")]
    public async Task ValidatePrincipal_AccessExpiryWrittenWithAnOffset_IsReadAsThatInstant()
    {
        // 10 minutes left, written in UTC+14: still fresh, no call. 30 seconds left in UTC-12: due.
        var fresh = (_time.GetUtcNow() + TimeSpan.FromMinutes(10)).ToOffset(TimeSpan.FromHours(14)).ToString("o", CultureInfo.InvariantCulture);
        await Events().ValidatePrincipal(Context(fresh));
        _coordinator.VerifyNoOtherCalls();

        var due = (_time.GetUtcNow() + TimeSpan.FromSeconds(30)).ToOffset(TimeSpan.FromHours(-12)).ToString("o", CultureInfo.InvariantCulture);
        _coordinator.Setup(c => c.RefreshAsync("sid-1", "RT-old", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SessionRefreshResult.Deferred(SessionRefreshResult.DeferredUnavailable));

        await Events().ValidatePrincipal(Context(due));

        _coordinator.Verify(c => c.RefreshAsync("sid-1", "RT-old", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-4/S1")]
    public async Task ValidatePrincipal_LaptopSleptForHoursAccessTokenLongGone_StillRefreshesInsteadOfSigningOut()
    {
        var context = Context(In(TimeSpan.FromHours(-9)));
        _coordinator.Setup(c => c.RefreshAsync("sid-1", "RT-old", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SessionRefreshResult.Refreshed(new AuthTokenPair("AT-new", "RT-new", 900, 12 * 24 * 3600), new AuthMe(_userId, "anna.k@example.com", ["User"])));

        await Events().ValidatePrincipal(context);

        context.ShouldRenew.ShouldBeTrue();
        context.Properties.GetTokenValue("refresh_token").ShouldBe("RT-new");
        context.Properties.ExpiresUtc.ShouldBe(_time.GetUtcNow().AddDays(12));
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-4/S1")]
    public async Task ValidatePrincipal_RefreshBeforeExpiryZero_OnlyRefreshesOnceTheTokenHasExpired()
    {
        var options = new SessionOptions { RefreshBeforeExpiry = TimeSpan.Zero };

        await Events(options).ValidatePrincipal(Context(In(TimeSpan.FromSeconds(1))));
        _coordinator.VerifyNoOtherCalls();

        _coordinator.Setup(c => c.RefreshAsync("sid-1", "RT-old", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SessionRefreshResult.Deferred(SessionRefreshResult.DeferredUnavailable));
        await Events(options).ValidatePrincipal(Context(In(TimeSpan.Zero)));
        _coordinator.Verify(c => c.RefreshAsync("sid-1", "RT-old", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [Trait("AC", "FEAT-004/US-4/S2")]
    [InlineData("")]
    [InlineData("not a date")]
    [InlineData("2026-13-45T99:00:00Z")]
    public async Task ValidatePrincipal_GarbageAccessExpiry_RejectsTheTicketWithoutCallingAuth(string expiry)
    {
        var context = Context(expiry);
        _authentication.Setup(a => a.SignOutAsync(It.IsAny<HttpContext>(), SessionCookie.Scheme, It.IsAny<AuthenticationProperties>())).Returns(Task.CompletedTask);

        await Events().ValidatePrincipal(context);

        context.Principal.ShouldBeNull();
        _coordinator.VerifyNoOtherCalls();
    }
}
