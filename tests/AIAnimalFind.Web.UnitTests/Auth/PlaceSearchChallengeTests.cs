using AIAnimalFind.Web.Auth;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace AIAnimalFind.Web.UnitTests.Auth;

/// <summary>An anonymous call of the JSON address search is answered 401 by the cookie scheme (SEC-F8A-01); pages keep the redirect to sign-in.</summary>
public sealed class PlaceSearchChallengeTests
{
    private static async Task<DefaultHttpContext> ChallengeAsync(string path)
    {
        var events = new SessionCookieEvents(
            new Mock<ISessionRefreshCoordinator>(MockBehavior.Strict).Object,
            Options.Create(new SessionOptions()),
            new FakeTimeProvider(),
            new FakeLogger<SessionCookieEvents>());
        var http = new DefaultHttpContext();
        http.Request.Path = path;
        var context = new RedirectContext<CookieAuthenticationOptions>(
            http,
            new AuthenticationScheme(SessionCookie.Scheme, null, typeof(CookieAuthenticationHandler)),
            new CookieAuthenticationOptions(),
            new AuthenticationProperties(),
            "/login");

        await events.RedirectToLogin(context);
        return http;
    }

    [Theory]
    [Trait("AC", "FEAT-008/US-1/S9")]
    [InlineData("/places/search")]
    [InlineData("/PLACES/SEARCH")]
    public async Task RedirectToLogin_ForThePlaceSearchEndpoint_Is401WithoutRedirect(string path)
    {
        var http = await ChallengeAsync(path);

        http.Response.StatusCode.ShouldBe(401);
        http.Response.Headers.Location.ToString().ShouldBeEmpty();
    }

    [Theory]
    [Trait("AC", "FEAT-008/US-1/S9")]
    [InlineData("/listings/new")]
    [InlineData("/places/search/x")]
    public async Task RedirectToLogin_ForPages_StillRedirectsToSignIn(string path)
    {
        var http = await ChallengeAsync(path);

        http.Response.StatusCode.ShouldBe(302);
        http.Response.Headers.Location.ToString().ShouldStartWith("/login?returnUrl=");
    }
}
