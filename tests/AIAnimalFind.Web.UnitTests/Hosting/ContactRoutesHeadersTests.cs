using AIAnimalFind.Web.Auth;
using AIAnimalFind.Web.Hosting;
using AIAnimalFind.Web.UnitTests.TestSupport;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace AIAnimalFind.Web.UnitTests.Hosting;

/// <summary>
/// The contact request pages and their POSTs are never cached (FEAT-011, T35): the Back button after sign-out must not show a request, and
/// the cache must never keep an answer. The middleware marks every response of the app, whatever the method and status; these rows pin the
/// contact routes. The sign-in redirect of a protected contact page carries a safe way back.
/// </summary>
public sealed class ContactRoutesHeadersTests
{
    private static readonly Guid _id = Guid.Parse("11111111-aaaa-4aaa-8aaa-111111111111");

    private static async Task<DefaultHttpContext> RunAsync(string path, string method, int status)
    {
        var context = new DefaultHttpContext();
        context.Request.Path = path;
        context.Request.Method = method;
        var response = RecordingResponseFeature.Install(context);
        var middleware = new NoStoreMiddleware(c =>
        {
            c.Response.StatusCode = status;
            return Task.CompletedTask;
        });

        await middleware.InvokeAsync(context);
        await response.FireOnStartingAsync();
        return context;
    }

    public static TheoryData<string, string, int> Rows()
    {
        var data = new TheoryData<string, string, int>();
        foreach (var status in new[] { 200, 302, 303, 400, 404, 409, 429, 503 })
        {
            data.Add($"/listings/{_id:D}/contact", "GET", status);
            data.Add($"/listings/{_id:D}/contact", "POST", status);
            data.Add("/my/contact-requests", "GET", status);
            data.Add($"/my/contact-requests/{_id:D}", "GET", status);
        }

        foreach (var action in new[] { "accept", "decline", "withdraw" })
        {
            foreach (var status in new[] { 303, 400 })
            {
                data.Add($"/my/contact-requests/{_id:D}/{action}", "POST", status);
            }
        }

        return data;
    }

    [Theory]
    [Trait("AC", "FEAT-011/NFR-Security")]
    [MemberData(nameof(Rows))]
    public async Task ContactRoutes_AreNoStore_ForEveryMethodAndStatus(string path, string method, int status)
    {
        var context = await RunAsync(path, method, status);

        context.Response.Headers.CacheControl.ToString().ShouldBe("no-store, no-cache");
        context.Response.Headers.Pragma.ToString().ShouldBe("no-cache");
    }

    [Fact]
    [Trait("AC", "FEAT-011/NFR-Security")]
    public void ContactRoutes_GetTheDefaultSecurityProfile_NoMapNoLocationNoGoogle()
    {
        foreach (var path in new[] { $"/listings/{_id:D}/contact", "/my/contact-requests", $"/my/contact-requests/{_id:D}", $"/my/contact-requests/{_id:D}/accept" })
        {
            var request = new PathString(path);
            ListingPaths.UsesLocationProfile(request).ShouldBeFalse(path);
            ListingPaths.UsesMap(request).ShouldBeFalse(path);
            ListingPaths.IsUploadPath(request).ShouldBeFalse(path);
        }
    }

    // ---- the sign-in redirect ----

    private static async Task<string> ChallengeAsync(string path, string query = "")
    {
        var events = new SessionCookieEvents(
            new Mock<ISessionRefreshCoordinator>(MockBehavior.Strict).Object,
            Options.Create(new SessionOptions()),
            new FakeTimeProvider(),
            new FakeLogger<SessionCookieEvents>());
        var http = new DefaultHttpContext();
        http.Request.Path = path;
        http.Request.QueryString = new QueryString(query);
        var context = new RedirectContext<CookieAuthenticationOptions>(
            http,
            new AuthenticationScheme(SessionCookie.Scheme, null, typeof(CookieAuthenticationHandler)),
            new CookieAuthenticationOptions(),
            new AuthenticationProperties(),
            "/login");

        await events.RedirectToLogin(context);
        http.Response.StatusCode.ShouldBe(302);
        return http.Response.Headers.Location.ToString();
    }

    [Theory]
    [Trait("AC", "FEAT-011/US-2/S9")]
    [InlineData("/my/contact-requests", "?box=sent&page=2")]
    [InlineData("/my/contact-requests/11111111-aaaa-4aaa-8aaa-111111111111", "")]
    [InlineData("/my/contact-requests/11111111-aaaa-4aaa-8aaa-111111111111", "?confirm=accept")]
    [InlineData("/listings/11111111-aaaa-4aaa-8aaa-111111111111/contact", "")]
    public async Task ASignedOutVisitor_OfAContactPage_IsSentToSignInAndComesBackToTheSamePage(string path, string query)
    {
        var location = await ChallengeAsync(path, query);

        location.ShouldBe("/login?returnUrl=" + Uri.EscapeDataString(path + query));
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-2/S9")]
    public async Task ASignedOutPost_OfAnAnswer_IsSentToSignIn_ButNotBackToThePostOnlyRoute()
    {
        var location = await ChallengeAsync($"/my/contact-requests/{_id:D}/accept");

        location.ShouldBe("/login?returnUrl=" + Uri.EscapeDataString(ReturnUrlPolicy.DefaultPath));
    }
}
