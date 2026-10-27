using AIAnimalFind.Web.Auth;
using AIAnimalFind.Web.Main;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace AIAnimalFind.Web.UnitTests.Main;

/// <summary>A refused token ends the session and goes to sign-in; a refused permission goes to access denied; nothing else is touched.</summary>
public sealed class MainResultNavigationTests
{
    private sealed class RecordingNavigation : NavigationManager
    {
        public RecordingNavigation() => Initialize("https://web.test/", "https://web.test/");

        public string? Target { get; private set; }

        protected override void NavigateToCore(string uri, NavigationOptions options) => Target = uri;
    }

    private readonly RecordingNavigation _navigation = new();
    private readonly Mock<IAuthenticationService> _authentication = new();

    private DefaultHttpContext Context()
    {
        var services = new ServiceCollection().AddSingleton(_authentication.Object).BuildServiceProvider();
        return new DefaultHttpContext { RequestServices = services };
    }

    private MainResultNavigation Navigation() => new(new RedirectManager(_navigation));

    private static MainFailure Failure(int status, string? code = null) => new(status, code, MainFailure.NoFieldErrors, null, null, null);

    [Fact]
    [Trait("AC", "FEAT-005/US-5/S4")]
    public async Task Handle_401_DeletesTheSessionAndGoesToSignInWithASafeWayBack()
    {
        var handled = await Navigation().TryHandleAsync(Context(), Failure(401), "/listings/new");

        handled.ShouldBeTrue();
        _navigation.Target.ShouldBe("/login?returnUrl=%2Flistings%2Fnew&reason=session-ended");
        _authentication.Verify(a => a.SignOutAsync(It.IsAny<HttpContext>(), SessionCookie.Scheme, It.IsAny<AuthenticationProperties>()), Times.Once);
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-5/S4")]
    [InlineData("https://evil.example/")]
    [InlineData("//evil.example")]
    [InlineData("/\\evil")]
    [InlineData("javascript:alert(1)")]
    [InlineData("")]
    public async Task Handle_401_NeverSendsThePersonToAForeignAddress(string returnTo)
    {
        await Navigation().TryHandleAsync(Context(), Failure(401), returnTo);

        _navigation.Target.ShouldNotBeNull();
        _navigation.Target.ShouldStartWith("/login?returnUrl=");
        Uri.UnescapeDataString(_navigation.Target).ShouldNotContain("evil");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-5/S4")]
    public async Task Handle_403_GoesToAccessDeniedAndKeepsTheSession()
    {
        var handled = await Navigation().TryHandleAsync(Context(), Failure(403), "/my/listings");

        handled.ShouldBeTrue();
        _navigation.Target.ShouldBe("/access-denied");
        _authentication.Verify(a => a.SignOutAsync(It.IsAny<HttpContext>(), It.IsAny<string?>(), It.IsAny<AuthenticationProperties>()), Times.Never);
    }

    [Theory]
    [InlineData(400, null)]
    [InlineData(404, null)]
    [InlineData(429, null)]
    [InlineData(503, "auth-keys-unavailable")]
    [InlineData(503, "photo-store-unavailable")]
    [InlineData(500, null)]
    public async Task Handle_Anything_Else_IsLeftToThePage(int status, string? code)
    {
        var handled = await Navigation().TryHandleAsync(Context(), Failure(status, code), "/my/listings");

        handled.ShouldBeFalse();
        _navigation.Target.ShouldBeNull();
        _authentication.Verify(a => a.SignOutAsync(It.IsAny<HttpContext>(), It.IsAny<string?>(), It.IsAny<AuthenticationProperties>()), Times.Never);
    }

    [Fact]
    public async Task Handle_NoAnswer_IsLeftToThePage()
    {
        var handled = await Navigation().TryHandleAsync(Context(), MainFailure.Unavailable(MainUnavailableReason.Timeout), "/my/listings");

        handled.ShouldBeFalse();
    }

    [Fact]
    public async Task Handle_NullArguments_Throw()
    {
        await Should.ThrowAsync<ArgumentNullException>(() => Navigation().TryHandleAsync(null!, Failure(401), "/"));
        await Should.ThrowAsync<ArgumentNullException>(() => Navigation().TryHandleAsync(Context(), null!, "/"));
    }

    [Fact]
    [Trait("AC", "FEAT-009/US-1/S12")]
    public async Task Handle_StatusAndCode_401_SignsOutAndGoesToSignInWithTheSessionEndedNote()
    {
        var handled = await Navigation().TryHandleAsync(Context(), 401, null, "/admin/users?q=anna");

        handled.ShouldBeTrue();
        _navigation.Target.ShouldBe("/login?returnUrl=%2Fadmin%2Fusers%3Fq%3Danna&reason=session-ended");
        _authentication.Verify(a => a.SignOutAsync(It.IsAny<HttpContext>(), SessionCookie.Scheme, It.IsAny<AuthenticationProperties>()), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-009/US-1/S12")]
    public async Task Handle_StatusAndCode_403WithoutCode_GoesToAccessDenied()
    {
        var handled = await Navigation().TryHandleAsync(Context(), 403, null, "/admin/users");

        handled.ShouldBeTrue();
        _navigation.Target.ShouldBe("/access-denied");
        _authentication.Verify(a => a.SignOutAsync(It.IsAny<HttpContext>(), It.IsAny<string?>(), It.IsAny<AuthenticationProperties>()), Times.Never);
    }

    [Theory]
    [InlineData(403, "own-listing")]
    [InlineData(409, "last-admin")]
    [InlineData(409, null)]
    [InlineData(429, null)]
    [InlineData(null, null)]
    public async Task Handle_StatusAndCode_Anything_Else_IsLeftToThePage(int? status, string? code)
    {
        var handled = await Navigation().TryHandleAsync(Context(), status, code, "/admin/users");

        handled.ShouldBeFalse();
        _navigation.Target.ShouldBeNull();
    }
}
