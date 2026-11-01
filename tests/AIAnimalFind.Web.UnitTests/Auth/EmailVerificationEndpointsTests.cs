using System.Security.Claims;
using AIAnimalFind.Web.Auth;
using AIAnimalFind.Web.Hosting;
using AIAnimalFind.Web.UnitTests.TestSupport;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Primitives;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace AIAnimalFind.Web.UnitTests.Auth;

/// <summary>
/// The Web endpoints of e-mail verification (FEAT-013 T13): the antiforgery gate, that the token only travels in the form, every Auth result as a
/// redirect with a fixed result name, the forced session refresh, the security headers of the link page, and the cookie re-issue of the seam.
/// </summary>
public sealed class EmailVerificationEndpointsTests : IDisposable
{
    private const string Token = "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA";

    private readonly Mock<IAntiforgery> _antiforgery = new();
    private readonly Mock<IAuthApiClient> _client = new(MockBehavior.Strict);
    private readonly Mock<ISessionVerificationRefresh> _refresh = new(MockBehavior.Strict);
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 11, 1, 12, 0, 0, TimeSpan.Zero));
    private readonly Mock<IAuthenticationService> _authentication = new();
    private readonly DefaultHttpContext _http = new();

    public EmailVerificationEndpointsTests()
    {
        _http.RequestServices = new ServiceCollection().AddSingleton(_authentication.Object).BuildServiceProvider();
        _http.Response.Body = new MemoryStream();
        _refresh.Setup(r => r.RefreshAsync(It.IsAny<HttpContext>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);
    }

    public void Dispose()
    {
        _http.Response.Body.Dispose();
    }

    private void Form(string? token)
    {
        _http.Request.Method = "POST";
        _http.Request.ContentType = "application/x-www-form-urlencoded";
        var fields = new Dictionary<string, StringValues>();
        if (token is not null)
        {
            fields["token"] = token;
        }

        _http.Request.Form = new FormCollection(fields);
    }

    private void SignedIn(bool verified = false)
    {
        var principal = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim("sid", "sid-1"), new Claim("email", "anna.k@example.com"), new Claim("email_verified", verified ? "true" : "false")], SessionCookie.Scheme));
        _http.User = principal;
        var properties = new AuthenticationProperties();
        properties.StoreTokens([
            new AuthenticationToken { Name = "access_token", Value = "AT-secret" },
            new AuthenticationToken { Name = "refresh_token", Value = "RT-secret" },
        ]);
        _authentication.Setup(a => a.AuthenticateAsync(_http, SessionCookie.Scheme))
            .ReturnsAsync(AuthenticateResult.Success(new AuthenticationTicket(principal, properties, SessionCookie.Scheme)));
    }

    private static AuthResult<T> Failed<T>(int status, string? code = null, TimeSpan? retryAfter = null, DateTimeOffset? retryAt = null, AuthUnavailableReason? reason = null) =>
        AuthResult<T>.Failed(new AuthCallFailure(status, AuthCallFailure.NoFieldErrors, retryAfter, null, reason, false, code, retryAt));

    private async Task<(int Status, string Location)> ExecuteAsync(IResult result)
    {
        await result.ExecuteAsync(_http);
        return (_http.Response.StatusCode, _http.Response.Headers.Location.ToString());
    }

    // ---- confirm --------------------------------------------------------------------------------------------------------------

    [Fact]
    [Trait("AC", "FEAT-013/US-2/S6")]
    public async Task Confirm_InvalidAntiforgery_Is400_AndAuthIsNeverCalled()
    {
        Form(Token);
        _antiforgery.Setup(a => a.ValidateRequestAsync(_http)).ThrowsAsync(new AntiforgeryValidationException("bad"));

        var (status, location) = await ExecuteAsync(await EmailVerificationEndpoints.ConfirmAsync(_http, _antiforgery.Object, _client.Object, _refresh.Object));

        status.ShouldBe(400);
        location.ShouldBeEmpty();
        _client.VerifyNoOtherCalls();
        _refresh.VerifyNoOtherCalls();
    }

    [Theory]
    [Trait("AC", "FEAT-013/US-2/S1")]
    [Trait("AC", "FEAT-013/US-2/S5")]
    [InlineData(false, "verified")]
    [InlineData(true, "already")]
    public async Task Confirm_Accepted_RedirectsWithTheResult_AndTheTokenOnlyWentToAuth(bool already, string expected)
    {
        Form(Token);
        _client.Setup(c => c.ConfirmEmailAsync(Token, It.IsAny<CancellationToken>())).ReturnsAsync(AuthResult<VerificationConfirmed>.Success(new VerificationConfirmed(already)));

        var (status, location) = await ExecuteAsync(await EmailVerificationEndpoints.ConfirmAsync(_http, _antiforgery.Object, _client.Object, _refresh.Object));

        status.ShouldBe(303);
        location.ShouldBe($"/verify-email?result={expected}");
        location.ShouldNotContain(Token);
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-2/S1")]
    public async Task Confirm_InASignedInBrowser_RefreshesTheSessionOnce_Anonymous_TouchesNoSession()
    {
        _client.Setup(c => c.ConfirmEmailAsync(Token, It.IsAny<CancellationToken>())).ReturnsAsync(AuthResult<VerificationConfirmed>.Success(new VerificationConfirmed(false)));

        Form(Token);
        await EmailVerificationEndpoints.ConfirmAsync(_http, _antiforgery.Object, _client.Object, _refresh.Object);
        _refresh.Verify(r => r.RefreshAsync(It.IsAny<HttpContext>(), It.IsAny<CancellationToken>()), Times.Never);

        SignedIn();
        Form(Token);
        await EmailVerificationEndpoints.ConfirmAsync(_http, _antiforgery.Object, _client.Object, _refresh.Object);
        _refresh.Verify(r => r.RefreshAsync(_http, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [Trait("AC", "FEAT-013/US-2/S2")]
    [Trait("AC", "FEAT-013/US-2/S3")]
    [InlineData(400, "verification-link-invalid", "invalid")]
    [InlineData(410, "verification-link-expired", "expired")]
    [InlineData(410, "verification-link-no-longer-valid", "no-longer-valid")]
    [InlineData(429, null, "throttled")]
    public async Task Confirm_Refused_RedirectsWithAFixedResultName_AndTouchesNoSession(int status, string? code, string expected)
    {
        SignedIn();
        Form(Token);
        _client.Setup(c => c.ConfirmEmailAsync(Token, It.IsAny<CancellationToken>())).ReturnsAsync(Failed<VerificationConfirmed>(status, code));

        var (code303, location) = await ExecuteAsync(await EmailVerificationEndpoints.ConfirmAsync(_http, _antiforgery.Object, _client.Object, _refresh.Object));

        code303.ShouldBe(303);
        location.ShouldBe($"/verify-email?result={expected}");
        _refresh.Verify(r => r.RefreshAsync(It.IsAny<HttpContext>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-2/S4")]
    public async Task Confirm_AuthDown_ShowsTheRetryText_NotAnInvalidLink()
    {
        Form(Token);
        _client.Setup(c => c.ConfirmEmailAsync(Token, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Failed<VerificationConfirmed>(503, reason: AuthUnavailableReason.ServerError));

        var (_, location) = await ExecuteAsync(await EmailVerificationEndpoints.ConfirmAsync(_http, _antiforgery.Object, _client.Object, _refresh.Object));

        location.ShouldBe("/verify-email?result=unavailable");
    }

    [Theory]
    [Trait("AC", "FEAT-013/US-2/S4")]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Confirm_WithoutAToken_IsInvalid_AndAuthIsNotCalled(string? token)
    {
        Form(token);

        var (_, location) = await ExecuteAsync(await EmailVerificationEndpoints.ConfirmAsync(_http, _antiforgery.Object, _client.Object, _refresh.Object));

        location.ShouldBe("/verify-email?result=invalid");
        _client.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-2/S6")]
    public async Task Confirm_ANonFormRequest_IsInvalid_AndAuthIsNotCalled()
    {
        _http.Request.Method = "POST";
        _http.Request.ContentType = "application/json";

        var (_, location) = await ExecuteAsync(await EmailVerificationEndpoints.ConfirmAsync(_http, _antiforgery.Object, _client.Object, _refresh.Object));

        location.ShouldBe("/verify-email?result=invalid");
        _client.VerifyNoOtherCalls();
    }

    // ---- resend --------------------------------------------------------------------------------------------------------------

    private Task<IResult> ResendAsync() => EmailVerificationEndpoints.ResendAsync(_http, _antiforgery.Object, _client.Object, _refresh.Object, _time);

    [Fact]
    [Trait("AC", "FEAT-013/US-3/S1")]
    public async Task Resend_InvalidAntiforgery_Is400_AndAuthIsNeverCalled()
    {
        SignedIn();
        _antiforgery.Setup(a => a.ValidateRequestAsync(_http)).ThrowsAsync(new AntiforgeryValidationException("bad"));

        (await ExecuteAsync(await ResendAsync())).Status.ShouldBe(400);

        _client.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-3/S1")]
    public async Task Resend_Sent_RedirectsToTheStatusPage_SendingTheSessionTokenAsBearer()
    {
        SignedIn();
        _client.Setup(c => c.ResendVerificationAsync("AT-secret", It.IsAny<CancellationToken>())).ReturnsAsync(AuthResult<VerificationRequested>.Success(new VerificationRequested(false)));

        var (status, location) = await ExecuteAsync(await ResendAsync());

        (status, location).ShouldBe((303, "/account/email-verification?result=sent"));
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-3/S6")]
    public async Task Resend_AlreadyVerified_RefreshesTheCookie_AndSaysSo()
    {
        SignedIn();
        _client.Setup(c => c.ResendVerificationAsync("AT-secret", It.IsAny<CancellationToken>())).ReturnsAsync(AuthResult<VerificationRequested>.Success(new VerificationRequested(true)));

        var (_, location) = await ExecuteAsync(await ResendAsync());

        location.ShouldBe("/account/email-verification?result=already");
        _refresh.Verify(r => r.RefreshAsync(_http, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-3/S2")]
    public async Task Resend_Cooldown_RedirectsWithTheRetryTime()
    {
        SignedIn();
        var at = _time.GetUtcNow().AddSeconds(42);
        _client.Setup(c => c.ResendVerificationAsync("AT-secret", It.IsAny<CancellationToken>()))
            .ReturnsAsync(Failed<VerificationRequested>(429, "verification-resend-cooldown", TimeSpan.FromSeconds(42), at));

        var (_, location) = await ExecuteAsync(await ResendAsync());

        location.ShouldBe($"/account/email-verification?result=cooldown&until={at.ToUnixTimeSeconds()}");
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-3/S3")]
    public async Task Resend_HourlyLimit_RedirectsWithTheRetryTime()
    {
        SignedIn();
        var at = _time.GetUtcNow().AddMinutes(25);
        _client.Setup(c => c.ResendVerificationAsync("AT-secret", It.IsAny<CancellationToken>()))
            .ReturnsAsync(Failed<VerificationRequested>(429, "verification-resend-hourly-limit", TimeSpan.FromMinutes(25), at));

        var (_, location) = await ExecuteAsync(await ResendAsync());

        location.ShouldBe($"/account/email-verification?result=hourly-limit&until={at.ToUnixTimeSeconds()}");
    }

    [Theory]
    [Trait("AC", "FEAT-013/US-3/S4")]
    [InlineData(503, "verification-email-unavailable", false)]
    [InlineData(500, null, true)]
    public async Task Resend_BudgetOrProviderOrAuthDown_RedirectsWithTheUnavailableResult(int status, string? code, bool authDown)
    {
        AuthUnavailableReason? reason = authDown ? AuthUnavailableReason.ServerError : null;
        SignedIn();
        _client.Setup(c => c.ResendVerificationAsync("AT-secret", It.IsAny<CancellationToken>())).ReturnsAsync(Failed<VerificationRequested>(status, code, TimeSpan.FromSeconds(60), reason: reason));

        var (_, location) = await ExecuteAsync(await ResendAsync());

        location.ShouldBe("/account/email-verification?result=unavailable");
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-3/S6")]
    public async Task Resend_ASessionThatAuthRefuses_SignsOutAndGoesToSignIn()
    {
        SignedIn();
        _client.Setup(c => c.ResendVerificationAsync("AT-secret", It.IsAny<CancellationToken>())).ReturnsAsync(Failed<VerificationRequested>(401));

        var (status, location) = await ExecuteAsync(await ResendAsync());

        status.ShouldBe(303);
        location.ShouldStartWith("/login?returnUrl=%2Faccount%2Femail-verification&reason=session-ended");
        _authentication.Verify(a => a.SignOutAsync(_http, SessionCookie.Scheme, null), Times.Once);
    }

    // ---- sync ------------------------------------------------------------------------------------------------------------------

    [Fact]
    [Trait("AC", "FEAT-013/US-2/S1")]
    public async Task Sync_RefreshesTheCookie_AndReturnsToTheStatusPage()
    {
        SignedIn();
        _refresh.Setup(r => r.NeedsSyncAsync(_http, It.IsAny<CancellationToken>())).ReturnsAsync(true);

        var (status, location) = await ExecuteAsync(await EmailVerificationEndpoints.SyncAsync(_http, _refresh.Object));

        (status, location).ShouldBe((303, "/account/email-verification?synced=1"));
        _refresh.Verify(r => r.RefreshAsync(_http, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-2/S1")]
    public async Task Sync_WhenNothingNeedsSyncing_RedirectsWithoutTouchingTheSession()
    {
        SignedIn();
        _refresh.Setup(r => r.NeedsSyncAsync(_http, It.IsAny<CancellationToken>())).ReturnsAsync(false);

        var (status, location) = await ExecuteAsync(await EmailVerificationEndpoints.SyncAsync(_http, _refresh.Object));

        (status, location).ShouldBe((303, "/account/email-verification?synced=1"));
        _refresh.Verify(r => r.RefreshAsync(It.IsAny<HttpContext>(), It.IsAny<CancellationToken>()), Times.Never);
        _authentication.Verify(a => a.SignInAsync(It.IsAny<HttpContext>(), It.IsAny<string?>(), It.IsAny<ClaimsPrincipal>(), It.IsAny<AuthenticationProperties?>()), Times.Never);
    }

    // ---- registration of the endpoints ------------------------------------------------------------------------------------------

    [Fact]
    [Trait("AC", "FEAT-013/US-2/S6")]
    public void Endpoints_ConfirmIsAnonymousOnPurpose_ResendAndSyncNeedASession_AllPostOrSyncGet_NotInOpenApi()
    {
        var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions());
        builder.Services.AddRouting();
        builder.Services.AddAuthorization();
        builder.Services.AddSingleton(Mock.Of<Microsoft.AspNetCore.Hosting.Server.IServer>(s => s.Features == new Microsoft.AspNetCore.Http.Features.FeatureCollection()));
        using var app = builder.Build();

        app.MapEmailVerification();

        var endpoints = ((IEndpointRouteBuilder)app).DataSources.SelectMany(source => source.Endpoints).OfType<RouteEndpoint>().ToDictionary(e => e.RoutePattern.RawText!);
        endpoints.Keys.Order().ShouldBe(["/account/email-verification/resend", "/account/email-verification/sync", "/verify-email/confirm"]);
        endpoints["/verify-email/confirm"].Metadata.GetMetadata<Microsoft.AspNetCore.Authorization.IAllowAnonymous>().ShouldNotBeNull();
        endpoints["/verify-email/confirm"].Metadata.GetMetadata<IHttpMethodMetadata>()!.HttpMethods.ShouldBe(["POST"]);
        endpoints["/account/email-verification/resend"].Metadata.GetOrderedMetadata<Microsoft.AspNetCore.Authorization.IAuthorizeData>().ShouldNotBeEmpty();
        endpoints["/account/email-verification/resend"].Metadata.GetMetadata<IHttpMethodMetadata>()!.HttpMethods.ShouldBe(["POST"]);
        endpoints["/account/email-verification/sync"].Metadata.GetOrderedMetadata<Microsoft.AspNetCore.Authorization.IAuthorizeData>().ShouldNotBeEmpty();
        endpoints.Values.ShouldAllBe(e => e.Metadata.GetMetadata<IExcludeFromDescriptionMetadata>()!.ExcludeFromDescription);
    }

    // ---- headers of the link page -----------------------------------------------------------------------------------------------

    private static IHostEnvironment Environment() => Mock.Of<IHostEnvironment>(e => e.EnvironmentName == "Development");

    private static async Task<IHeaderDictionary> HeadersAsync(string path)
    {
        var context = new DefaultHttpContext();
        context.Request.Scheme = "https";
        context.Request.Path = path;
        var response = RecordingResponseFeature.Install(context);
        var middleware = new SecurityHeadersMiddleware(
            _ => Task.CompletedTask, Environment(), Options.Create(new GoogleOptions { Enabled = false }));
        var noStore = new NoStoreMiddleware(middleware.InvokeAsync);

        await noStore.InvokeAsync(context);
        await response.FireOnStartingAsync();
        return context.Response.Headers;
    }

    [Theory]
    [Trait("AC", "FEAT-013/US-2/S6")]
    [InlineData("/verify-email")]
    [InlineData("/verify-email/confirm")]
    public async Task LinkPage_HasNoReferrer_NoStore_AndNoThirdPartySources(string path)
    {
        var headers = await HeadersAsync(path);

        headers["Referrer-Policy"].ToString().ShouldBe("no-referrer");
        headers.CacheControl.ToString().ShouldContain("no-store");
        headers.ContentSecurityPolicy.ToString().ShouldNotContain("http");
        headers.ContentSecurityPolicy.ToString().ShouldContain("default-src 'self'");
    }

    [Theory]
    [Trait("AC", "FEAT-013/US-2/S6")]
    [InlineData("/")]
    [InlineData("/account")]
    [InlineData("/account/email-verification")]
    public async Task OtherPages_KeepTheSameOriginReferrerPolicy(string path)
    {
        (await HeadersAsync(path))["Referrer-Policy"].ToString().ShouldBe("same-origin");
    }

    // ---- the seam, over the real cookie handler ---------------------------------------------------------------------------------

    [Fact]
    [Trait("AC", "FEAT-013/US-2/S1")]
    public async Task Seam_Refresh_ReissuesTheCookieWithTheVerifiedClaim_AndNewTokens()
    {
        var coordinator = new Mock<ISessionRefreshCoordinator>(MockBehavior.Strict);
        using var host = SessionCookieHost.Create(services => services.AddSingleton(coordinator.Object));
        var factory = host.Services.GetRequiredService<SessionTicketFactory>();
        var oldTokens = new AuthTokenPair("AT-old", "RT-old", 900, 14 * 24 * 3600);
        var userId = Guid.NewGuid();
        var first = host.NewContext();
        await SessionCookieHost.SignInAsync(first, factory.Create(oldTokens, new AuthMe(userId, "anna.k@example.com", ["User"], false), factory.AbsoluteEnd(oldTokens)));

        var request = host.NewContext(cookies: SessionCookieHost.CookiePairs(first));
        request.User = (await request.AuthenticateAsync(SessionCookie.Scheme)).Principal!;
        var sid = request.User.FindFirst("sid")!.Value;
        var newTokens = new AuthTokenPair("AT-new", "RT-new", 900, 14 * 24 * 3600);
        coordinator.Setup(c => c.RefreshAsync(sid, "RT-old", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SessionRefreshResult.Refreshed(newTokens, new AuthMe(userId, "anna.k@example.com", ["User"], true)));
        var seam = new SessionVerificationRefresh(Mock.Of<IAuthApiClient>(), coordinator.Object, host.Time, new FakeLogger<SessionVerificationRefresh>());

        (await seam.RefreshAsync(request, CancellationToken.None)).ShouldBeTrue();

        var after = host.NewContext(cookies: SessionCookieHost.CookiePairs(request));
        var result = await after.AuthenticateAsync(SessionCookie.Scheme);
        result.Principal!.FindFirst("email_verified")!.Value.ShouldBe("true");
        result.Properties.ShouldNotBeNull().GetTokenValue("access_token").ShouldBe("AT-new");
        result.Properties.GetTokenValue("refresh_token").ShouldBe("RT-new");
        coordinator.Verify(c => c.RefreshAsync(sid, "RT-old", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-2/S1")]
    public async Task Seam_NeedsSync_OnlyWhenTheCookieSaysNoAndAuthSaysYes()
    {
        var client = new Mock<IAuthApiClient>(MockBehavior.Strict);
        client.Setup(c => c.MeAsync("AT-secret", It.IsAny<CancellationToken>()))
            .ReturnsAsync(AuthResult<AuthMe>.Success(new AuthMe(Guid.NewGuid(), "anna.k@example.com", ["User"], true)));
        var seam = new SessionVerificationRefresh(client.Object, Mock.Of<ISessionRefreshCoordinator>(), _time, new FakeLogger<SessionVerificationRefresh>());

        SignedIn(verified: false);
        (await seam.NeedsSyncAsync(_http, CancellationToken.None)).ShouldBeTrue();

        SignedIn(verified: true);
        (await seam.NeedsSyncAsync(_http, CancellationToken.None)).ShouldBeFalse("a verified cookie never asks Auth");
        client.Verify(c => c.MeAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-013/NFR-Privacy")]
    public async Task NoLogLine_OfTheConfirmFlow_ContainsTheTokenOrTheAddress()
    {
        using var provider = new FakeLoggerProvider();
        using var factory = new LoggerFactory([provider]);
        var logger = factory.CreateLogger<AuthApiClient>();
        var handler = StubHttpMessageHandler.Responding(System.Net.HttpStatusCode.Gone, $$"""{"type":"https://aianimalfind.dev/problems/verification-link-expired","detail":"{{Token}} anna.k@example.com"}""");
        var http = new HttpClient(handler);
        var options = new AuthApiOptions { BaseUrl = "https://auth.test/", Timeout = TimeSpan.FromSeconds(5), LogoutTimeout = TimeSpan.FromSeconds(5) };
        AuthApiClient.Configure(http, options);
        var client = new AuthApiClient(http, Options.Create(options), logger);

        var result = await client.ConfirmEmailAsync(Token, CancellationToken.None);
        VerificationFailureMapper.Map(result.Failure, _time);

        provider.Collector.GetSnapshot().ShouldAllBe(record => !record.Message.Contains(Token, StringComparison.Ordinal) && !record.Message.Contains("anna.k", StringComparison.Ordinal));
        handler.Requests.Single().Uri!.ToString().ShouldNotContain(Token);
    }
}
