using AIAnimalFind.Web.Components.Layout;
using AIAnimalFind.Web.UnitTests.TestSupport;
using Bunit;

namespace AIAnimalFind.Web.UnitTests.Components;

/// <summary>QA edge cases for the header (US-5, US-8/S4): hostile and extreme email values, odd role sets.</summary>
public sealed class HeaderEdgeCaseTests : WebTestContext
{
    private IRenderedComponent<SiteHeader> RenderHeader(System.Security.Claims.ClaimsPrincipal principal) =>
        Render<SiteHeader>(parameters => parameters.AddCascadingValue(State(principal)));

    [Theory]
    [Trait("AC", "FEAT-004/US-8/S4")]
    [Trait("AC", "FEAT-004/US-5/S1")]
    [InlineData("a\"onmouseover=\"alert(1)@e.com")]
    [InlineData("a' autofocus onfocus='alert(1)@e.com")]
    [InlineData("</span><script>alert(1)</script>@e.com")]
    [InlineData("&lt;b&gt;@e.com")]
    public void Render_EmailThatTriesToBreakOutOfTheTitleAttributeOrTheElement_IsPlainText(string email)
    {
        var cut = RenderHeader(User(email, "User"));

        var span = cut.Find(".email");
        span.TextContent.ShouldBe(email);
        span.GetAttribute("title").ShouldBe(email);
        span.Attributes.Select(a => a.Name).OrderBy(n => n, StringComparer.Ordinal).ShouldBe(["class", "title"]);
        cut.FindAll("script").ShouldBeEmpty();
        cut.FindAll("b").ShouldBeEmpty();
        cut.FindAll("*").SelectMany(e => e.Attributes).Select(a => a.Name).ShouldNotContain(n => n.StartsWith("on", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-5/S1")]
    public void Render_LongestAllowedEmail_IsShownInFullInTheDomAndTheTitleSoCssCanTruncateIt()
    {
        var email = new string('a', 242) + "@example.com";
        email.Length.ShouldBe(254);

        var cut = RenderHeader(User(email, "User"));

        cut.Find(".email").TextContent.ShouldBe(email);
        cut.Find(".email").GetAttribute("title").ShouldBe(email);
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-5/S2")]
    public void Render_UnicodeEmailAndRoleNames_AreShownAsIs()
    {
        var cut = RenderHeader(User("zażółć@example.pl", "User", "Moderator", "Admin"));

        cut.Find(".email").TextContent.ShouldBe("zażółć@example.pl");
        cut.FindAll(".roles li").Select(li => li.TextContent).ShouldBe(["User", "Moderator", "Admin"]);
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-6/S4")]
    public void Render_RoleNamedLikeAdminButDifferentCase_DoesNotShowTheAdminLink()
    {
        var cut = RenderHeader(User("anna.k@example.com", "User", "admin", "ADMIN", "Admin "));

        cut.FindAll("a").Select(a => a.GetAttribute("href")).ShouldNotContain("/admin");
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-5/S1")]
    public void Render_SignOutForm_PostsToTheBffEndpointOnlyAndHasNoReturnUrlOrToken()
    {
        var cut = RenderHeader(User("anna.k@example.com", "User"));

        var form = cut.Find("form");
        form.GetAttribute("method").ShouldBe("post");
        form.GetAttribute("action").ShouldBe("/account/logout");
        form.QuerySelectorAll("input").Select(i => i.GetAttribute("name")).ShouldBe(["__RequestVerificationToken"]);
        cut.Markup.ShouldNotContain("eyJ");
    }
}
