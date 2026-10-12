using AIAnimalFind.Web.Auth;
using AIAnimalFind.Web.Components.Account;
using AIAnimalFind.Web.UnitTests.TestSupport;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace AIAnimalFind.Web.UnitTests.Components;

/// <summary>QA edge cases for the Google area markup: hostile return URLs, the static note, accessibility hooks, and which scripts load where.</summary>
public sealed class GoogleButtonEdgeCaseTests : WebTestContext
{
    private IRenderedComponent<GoogleSignInButton> RenderButton(string? returnUrl, string path = "/login")
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo(path);
        return Render<GoogleSignInButton>(parameters => parameters.Add(x => x.ReturnUrl, returnUrl));
    }

    [Theory]
    [Trait("AC", "FEAT-004/US-8/S4")]
    [Trait("AC", "FEAT-004/US-3/S1")]
    [InlineData("/a\"onmouseover=\"alert(1)")]
    [InlineData("/a'><script>alert(1)</script>")]
    [InlineData("/a&quot;b")]
    public void Render_ReturnUrlWithQuotesOrMarkup_StaysInsideItsAttributeAndAddsNoElementOrHandler(string returnUrl)
    {
        SetGoogle(enabled: true);

        var cut = RenderButton(returnUrl);

        var area = cut.Find("section[data-google-signin]");
        area.GetAttribute("data-return-url").ShouldBe(returnUrl);
        cut.FindAll("script").Count.ShouldBe(1, "only the module script of the button");
        cut.FindAll("*").SelectMany(e => e.Attributes).Select(a => a.Name).ShouldNotContain(n => n.StartsWith("on", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-3/S4")]
    public void Render_TheLinkNote_IsShownBeforeAnyClickAndWithoutScriptDependentText()
    {
        SetGoogle(enabled: true);

        var cut = RenderButton(null);

        var note = cut.Find("[data-google-note]");
        note.TextContent.ShouldBe("If you already have a password account with this Gmail address, signing in with Google links it and your password stops working.");
        note.ClassList.ShouldContain("hint");
        cut.Find("section").HasAttribute("hidden").ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-3/S9")]
    public void Render_TheAreaOffersAnAccessibleNameAndAPoliteLiveRegion_AndNeverAnInteractiveFallbackElement()
    {
        SetGoogle(enabled: true);

        var cut = RenderButton(null);

        cut.Find("section").GetAttribute("aria-label").ShouldBe("Sign in with Google");
        var status = cut.Find("[data-google-status]");
        status.GetAttribute("role").ShouldBe("status");
        status.GetAttribute("aria-live").ShouldBe("polite");
        status.TextContent.ShouldBeEmpty();
        cut.FindAll("a, button, input, form, iframe").ShouldBeEmpty("GIS adds its own button at run time; the server markup has no control");
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-3/S3")]
    public void Render_Twice_GivesTheSameMarkupAndNothingRandomLikeAVerifier()
    {
        SetGoogle(enabled: true);

        var first = RenderButton("/admin").Markup;
        var second = RenderButton("/admin").Markup;

        first.ShouldBe(second);
    }

    [Theory]
    [Trait("AC", "FEAT-004/BR-10")]
    [InlineData("/login?returnUrl=%2Fadmin")]
    [InlineData("/register#top")]
    [InlineData("/LOGIN")]
    public void Render_ButtonPagesWithQueryOrFragmentOrOtherCase_LoadTheOneScriptFromTheJsFolder(string path)
    {
        SetGoogle(enabled: true);

        var scripts = RenderButton(null, path).FindAll("script");

        scripts.Count.ShouldBe(1);
        scripts[0].GetAttribute("type").ShouldBe("module");
        scripts[0].GetAttribute("src")!.ShouldMatch(@"^/js/google-signin(\.[A-Za-z0-9_-]+)?\.js$");
        scripts[0].InnerHtml.ShouldBeEmpty();
    }

    [Theory]
    [Trait("AC", "FEAT-004/BR-10")]
    [InlineData("/account")]
    [InlineData("/admin")]
    [InlineData("/")]
    [InlineData("/error")]
    [InlineData("/login/")]
    [InlineData("/register/x")]
    public void Render_AnyOtherPage_ShowsNothingOfGoogleAndLoadsNothing(string path)
    {
        SetGoogle(enabled: true);

        var cut = RenderButton(null, path);

        cut.Markup.Trim().ShouldBeEmpty();
    }
}
