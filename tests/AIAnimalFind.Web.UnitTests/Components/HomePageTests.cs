using AIAnimalFind.Web.Components.Pages;
using AIAnimalFind.Web.UnitTests.TestSupport;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace AIAnimalFind.Web.UnitTests.Components;

public sealed class HomePageTests : WebTestContext
{
    private IRenderedComponent<Home> RenderHome(System.Security.Claims.ClaimsPrincipal? principal, string uri = "/")
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo(uri);
        return Render<Home>(parameters =>
        {
            if (principal is not null)
            {
                parameters.AddCascadingValue(State(principal));
            }
        });
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-4/S6")]
    public void Render_Anonymous_ShowsTheLinksAndNoMessage()
    {
        var cut = RenderHome(Anonymous());

        cut.FindAll("h1").Count.ShouldBe(1);
        cut.FindAll("a.choice-link").Select(l => l.GetAttribute("href")).ShouldBe(["/listings/new?type=lost", "/listings/new?type=found"]);
        cut.FindAll("a[href='/login'], a[href='/register'], a[href='/account']").ShouldBeEmpty();
        cut.FindAll("p.notice").ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-4/S7")]
    public void Render_SignedOutLocally_ShowsTheDeviceOnlyMessage()
    {
        var cut = RenderHome(Anonymous(), "/?signedOut=local");

        cut.Find("p.notice").TextContent.ShouldBe("You were signed out on this device.");
    }

    [Theory]
    [Trait("AC", "FEAT-004/US-4/S7")]
    [InlineData("/?signedOut=yes")]
    [InlineData("/?signedOut=LOCAL")]
    [InlineData("/?signedOut=%3Cb%3Ex%3C%2Fb%3E")]
    [InlineData("/?signedOut=")]
    public void Render_AnyOtherValue_ShowsNoMessage(string uri)
    {
        var cut = RenderHome(Anonymous(), uri);

        cut.FindAll("p.notice").ShouldBeEmpty();
        cut.FindAll("b").ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-4/S6")]
    public void Render_SignedIn_ShowsNoSignInAndNoAccountLink()
    {
        var cut = RenderHome(User());

        cut.FindAll("a[href='/account']").ShouldBeEmpty();
        cut.FindAll("a[href='/login']").ShouldBeEmpty();
        cut.FindAll("a[href='/register']").ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-4/S6")]
    public void Render_WithoutAuthenticationState_IsTheAnonymousPage()
    {
        RenderHome(null).FindAll("a.choice-link").Count.ShouldBe(2);
    }
}
