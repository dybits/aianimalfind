using System.Security.Claims;
using AIAnimalFind.Web.Auth;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Moq;

namespace AIAnimalFind.Web.UnitTests.Auth;

public sealed class SignOutEndpointTests : IDisposable
{
    private readonly Mock<IAntiforgery> _antiforgery = new();
    private readonly Mock<IAuthApiClient> _client = new(MockBehavior.Strict);
    private readonly Mock<IAuthenticationService> _authentication = new();
    private readonly FakeLoggerProvider _logs = new();
    private readonly LoggerFactory _loggerFactory;
    private readonly DefaultHttpContext _http = new();

    public SignOutEndpointTests()
    {
        _loggerFactory = new LoggerFactory([_logs]);
        _http.RequestServices = new ServiceCollection().AddSingleton(_authentication.Object).AddSingleton<ILoggerFactory>(_loggerFactory).BuildServiceProvider();
    }

    public void Dispose()
    {
        _loggerFactory.Dispose();
        _logs.Dispose();
    }

    private void SignedIn(bool withTokens = true)
    {
        var principal = new ClaimsPrincipal(new ClaimsIdentity([new Claim("sid", "sid-1"), new Claim("email", "anna.k@example.com")], SessionCookie.Scheme));
        _http.User = principal;
        var properties = new AuthenticationProperties();
        if (withTokens)
        {
            properties.StoreTokens([
                new AuthenticationToken { Name = "access_token", Value = "AT-secret" },
                new AuthenticationToken { Name = "refresh_token", Value = "RT-secret" },
            ]);
        }

        _authentication.Setup(a => a.AuthenticateAsync(_http, SessionCookie.Scheme))
            .ReturnsAsync(AuthenticateResult.Success(new AuthenticationTicket(principal, properties, SessionCookie.Scheme)));
    }

    private Task<IResult> RunAsync() => SignOutEndpoint.HandleAsync(_http, _antiforgery.Object, _client.Object, _loggerFactory);

    private async Task<(int Status, string? Location)> ExecuteAsync(IResult result)
    {
        _http.Response.Body = new MemoryStream();
        await result.ExecuteAsync(_http);
        return (_http.Response.StatusCode, _http.Response.Headers.Location.ToString());
    }

    private void VerifySignedOut(Times times) =>
        _authentication.Verify(a => a.SignOutAsync(_http, SessionCookie.Scheme, null), times);

    [Fact]
    [Trait("AC", "FEAT-004/US-4/S8")]
    [Trait("AC", "FEAT-004/US-8/S3")]
    public async Task HandleAsync_InvalidAntiforgery_Returns400AndChangesNothing()
    {
        SignedIn();
        _antiforgery.Setup(a => a.ValidateRequestAsync(_http)).ThrowsAsync(new AntiforgeryValidationException("bad token"));

        var result = await RunAsync();

        var (status, location) = await ExecuteAsync(result);
        status.ShouldBe(400);
        location.ShouldBeEmpty();
        _http.Response.Body.Position = 0;
        var body = new StreamReader(_http.Response.Body).ReadToEnd();
        body.ShouldContain("Something went wrong. Please reload the page and try again.");
        body.ShouldNotContain("antiforgery", Case.Insensitive);
        body.ShouldNotContain("bad token");
        _client.VerifyNoOtherCalls();
        VerifySignedOut(Times.Never());
        _logs.Collector.GetSnapshot().ShouldNotContain(r => r.Id.Id == 7301);
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-4/S6")]
    public async Task HandleAsync_AuthConfirms_RevokesTheSessionDeletesTheCookieAndGoesHome()
    {
        SignedIn();
        _client.Setup(c => c.LogoutAsync("AT-secret", "RT-secret", It.IsAny<CancellationToken>())).ReturnsAsync(AuthResult<AuthUnit>.Success(new AuthUnit()));

        var (status, location) = await ExecuteAsync(await RunAsync());

        status.ShouldBe(303);
        location.ShouldBe("/");
        _client.Verify(c => c.LogoutAsync("AT-secret", "RT-secret", It.IsAny<CancellationToken>()), Times.Once);
        VerifySignedOut(Times.Once());
    }

    [Theory]
    [Trait("AC", "FEAT-004/US-4/S7")]
    [InlineData(401)]
    [InlineData(429)]
    [InlineData(0)]
    public async Task HandleAsync_AuthDoesNotConfirm_StillDeletesTheCookieAndSaysSoOnTheHomePage(int status)
    {
        SignedIn();
        var failure = status == 0
            ? AuthCallFailure.Unavailable(AuthUnavailableReason.Timeout)
            : new AuthCallFailure(status, AuthCallFailure.NoFieldErrors, null, null, null);
        _client.Setup(c => c.LogoutAsync("AT-secret", "RT-secret", It.IsAny<CancellationToken>())).ReturnsAsync(AuthResult<AuthUnit>.Failed(failure));

        var (code, location) = await ExecuteAsync(await RunAsync());

        code.ShouldBe(303);
        location.ShouldBe("/?signedOut=local");
        VerifySignedOut(Times.Once());
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-4/S7")]
    public async Task HandleAsync_RequestAbortedDuringLogout_StillDeletesTheCookie()
    {
        SignedIn();
        _client.Setup(c => c.LogoutAsync("AT-secret", "RT-secret", It.IsAny<CancellationToken>())).ThrowsAsync(new OperationCanceledException());

        var (_, location) = await ExecuteAsync(await RunAsync());

        location.ShouldBe("/?signedOut=local");
        VerifySignedOut(Times.Once());
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-4/S7")]
    public async Task HandleAsync_TicketWithoutTokens_MakesNoAuthCallButEndsTheSession()
    {
        SignedIn(withTokens: false);

        var (_, location) = await ExecuteAsync(await RunAsync());

        location.ShouldBe("/?signedOut=local");
        _client.VerifyNoOtherCalls();
        VerifySignedOut(Times.Once());
    }

    [Theory]
    [Trait("AC", "FEAT-004/US-4/S6")]
    [Trait("AC", "FEAT-004/US-8/S5")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task HandleAsync_Logs7301WithSessionIdAndConfirmationButNoToken(bool confirmed)
    {
        SignedIn();
        _client.Setup(c => c.LogoutAsync("AT-secret", "RT-secret", It.IsAny<CancellationToken>()))
            .ReturnsAsync(confirmed ? AuthResult<AuthUnit>.Success(new AuthUnit()) : AuthResult<AuthUnit>.Failed(AuthCallFailure.Unavailable(AuthUnavailableReason.Timeout)));

        await RunAsync();

        var record = _logs.Collector.GetSnapshot().ShouldHaveSingleItem();
        record.Id.Id.ShouldBe(7301);
        record.Message.ShouldContain("sid-1");
        record.Message.ShouldContain(confirmed ? "True" : "False");
        record.Message.ShouldNotContain("secret");
        record.Message.ShouldNotContain("anna");
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-4/S8")]
    public async Task MapSignOut_Endpoint_RequiresAuthorizationAndIsNotAnonymousNorDocumented()
    {
        await using var app = WebApplication.CreateBuilder().Build();
        app.MapSignOut();

        var endpoint = ((IEndpointRouteBuilder)app).DataSources.SelectMany(d => d.Endpoints).OfType<RouteEndpoint>().Single();

        endpoint.RoutePattern.RawText.ShouldBe("/account/logout");
        endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()!.HttpMethods.ShouldBe(["POST"]);
        endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>().ShouldNotBeEmpty();
        endpoint.Metadata.GetMetadata<IAllowAnonymous>().ShouldBeNull();
        endpoint.Metadata.GetMetadata<IExcludeFromDescriptionMetadata>()!.ExcludeFromDescription.ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-4/S8")]
    public async Task HandleAsync_NullContext_Throws()
    {
        await Should.ThrowAsync<ArgumentNullException>(async () =>
            await SignOutEndpoint.HandleAsync(null!, _antiforgery.Object, _client.Object, _loggerFactory));
        Should.Throw<ArgumentNullException>(() => SignOutEndpoint.MapSignOut(null!));
    }
}
