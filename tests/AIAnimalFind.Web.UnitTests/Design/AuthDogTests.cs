using System.Text.RegularExpressions;
using AIAnimalFind.Web.Auth;
using AIAnimalFind.Web.Components.Account;
using AIAnimalFind.Web.Components.Pages;
using AIAnimalFind.Web.UnitTests.TestSupport;
using Bunit;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace AIAnimalFind.Web.UnitTests.Design;

/// <summary>FEAT-014 slice 9b: the animated dog is decoration, drawn inline, moved by a script that never touches what is typed.</summary>
public sealed partial class AuthDogTests : WebTestContext
{
    [GeneratedRegex(@"addEventListener\('change'")]
    private static partial Regex ChangeListener();

    private static string Script()
    {
        var text = File.ReadAllText(Path.Combine(SourceTree.WebProject, "wwwroot", "js", "auth-dog.js"));
        return string.Join('\n', text.Split('\n').Where(line => !line.TrimStart().StartsWith("//", StringComparison.Ordinal)));
    }

    // ---- the component

    [Fact]
    [Trait("AC", "FEAT-014/S9b")]
    public void Dog_IsOneDecorativeSvgAtRest_WithTwoEyesTwoGlintsAndTwoEars()
    {
        var cut = Render<AuthDog>();

        var svg = cut.Find("svg[data-dog]");
        svg.GetAttribute("aria-hidden").ShouldBe("true");
        svg.GetAttribute("focusable").ShouldBe("false");
        svg.GetAttribute("data-dog-state").ShouldBe("rest");
        svg.GetAttribute("viewBox").ShouldBe("0 0 400 400");
        svg.ClassList.ShouldBe(["dog"]);
        cut.FindAll("[data-dog-eye]").Count.ShouldBe(2);
        cut.FindAll("[data-dog-glint]").Count.ShouldBe(2);
        cut.FindAll("path.dog-ear.dog-ear-left").Count.ShouldBe(1);
        cut.FindAll("path.dog-ear.dog-ear-right").Count.ShouldBe(1);
        cut.Markup.ShouldNotContain("style=");
        cut.FindAll("[id]").ShouldBeEmpty("two dogs can be on one page");
        svg.TextContent.Trim().ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-014/S9b")]
    public void Dog_TheEarsComeLast_SoTheyPassOverTheEyes()
    {
        var cut = Render<AuthDog>();

        var children = cut.Find("svg").Children.ToList();
        var lastTwo = children.TakeLast(2).Select(c => c.ClassList.Contains("dog-ear")).ToList();
        lastTwo.ShouldBe([true, true]);
        children.FindIndex(c => c.HasAttribute("data-dog-eye")).ShouldBeLessThan(children.FindIndex(c => c.ClassList.Contains("dog-ear")));
    }

    [Fact]
    [Trait("AC", "FEAT-014/S9b")]
    public void Dog_Small_AddsItsClassAndTheRoundHeadViewBox()
    {
        var cut = Render<AuthDog>(p => p.Add(d => d.Small, true));

        var svg = cut.Find("svg");
        svg.ClassList.ShouldBe(["dog", "dog-small"]);
        svg.GetAttribute("viewBox").ShouldBe("48 44 304 304");
    }

    // ---- the pages

    private IRenderedComponent<T> RenderPage<T>()
        where T : Microsoft.AspNetCore.Components.IComponent =>
        Render<T>(p => p.AddCascadingValue(new DefaultHttpContext()));

    [Fact]
    [Trait("AC", "FEAT-014/S9b")]
    public void SignInAndCreateAccount_HaveTheDogInTheHiddenSidePanel_AndTheSmallHeadBesideTheHeading()
    {
        Services.AddSingleton(new Mock<ISignInService>().Object);
        Services.AddSingleton<RedirectManager>();

        var login = RenderPage<Login>();
        var register = RenderPage<Register>();

        foreach (var page in new[] { login.Markup, register.Markup })
        {
            page.ShouldContain("data-dog");
        }

        login.Find(".auth-side[aria-hidden=true] svg[data-dog]").ShouldNotBeNull();
        register.Find(".auth-side[aria-hidden=true] svg[data-dog]").ShouldNotBeNull();
        login.FindAll("svg[data-dog]").Count.ShouldBe(2);
        register.FindAll("svg[data-dog]").Count.ShouldBe(2);
        login.Find(".auth-head h1").TextContent.ShouldBe("Sign in");
        register.Find(".auth-head h1").TextContent.ShouldBe("Create account");
        login.Find(".auth-head svg.dog-small[data-dog][aria-hidden=true]").ShouldNotBeNull();
        register.Find(".auth-head svg.dog-small[data-dog][aria-hidden=true]").ShouldNotBeNull();
        login.FindAll(".auth-side .dog-small").ShouldBeEmpty();
        login.FindAll(".auth-side img").ShouldBeEmpty("the static picture is replaced by the inline dog");
        login.FindAll("input[autofocus], h1").Count.ShouldBeGreaterThan(0);
    }

    [Fact]
    [Trait("AC", "FEAT-014/S9b")]
    public void AccountDelete_HasAPasswordFieldButNoDog()
    {
        var source = File.ReadAllText(Path.Combine(SourceTree.WebProject, "Components", "Pages", "AccountDelete.razor"));

        source.ShouldContain("PasswordInput");
        source.ShouldNotContain("AuthDog");
        source.ShouldNotContain("AuthSide");
    }

    [Fact]
    [Trait("AC", "FEAT-014/S9b")]
    public void App_LoadsTheScriptAsAModuleRightAfterForms_AndAddsNoInlineScript()
    {
        var app = File.ReadAllText(Path.Combine(SourceTree.WebProject, "Components", "App.razor"));

        var forms = app.IndexOf("js/forms.js", StringComparison.Ordinal);
        var dog = app.IndexOf("js/auth-dog.js", StringComparison.Ordinal);
        forms.ShouldBeGreaterThan(0);
        dog.ShouldBeGreaterThan(forms);
        app.ShouldContain("<script type=\"module\" src=\"/@Assets[\"js/auth-dog.js\"]\"></script>");
        Regex.Matches(app, "<script(?![^>]*\\bsrc=)").ShouldBeEmpty();
    }

    // ---- the script, read as text (there is no JavaScript runner here; the behaviour is a manual check)

    [Theory]
    [Trait("AC", "FEAT-014/S9b")]
    [InlineData(".value")]
    [InlineData(".length")]
    [InlineData("keydown")]
    [InlineData("keyup")]
    [InlineData("keypress")]
    [InlineData("beforeinput")]
    [InlineData("'input'")]
    [InlineData("composition")]
    [InlineData("fetch(")]
    [InlineData("XMLHttpRequest")]
    [InlineData("sendBeacon")]
    [InlineData("WebSocket")]
    [InlineData("localStorage")]
    [InlineData("sessionStorage")]
    [InlineData("indexedDB")]
    [InlineData("document.cookie")]
    [InlineData("console.")]
    [InlineData(".style")]
    [InlineData("innerHTML")]
    [InlineData("eval(")]
    [InlineData("setAttribute('type'")]
    [InlineData(".type =")]
    public void Script_NeverReadsATypedValue_ListensToNoKey_SendsNothing_AndUsesNoStyle(string banned)
    {
        Script().ShouldNotContain(banned);
    }

    [Theory]
    [Trait("AC", "FEAT-014/S9b")]
    [InlineData("aria-pressed")]
    [InlineData("passive: true")]
    [InlineData("requestAnimationFrame")]
    [InlineData("prefers-reduced-motion")]
    [InlineData("AbortController")]
    [InlineData("pagehide")]
    [InlineData("pageshow")]
    [InlineData("MutationObserver")]
    [InlineData("attributeFilter: ['aria-pressed']")]
    public void Script_HasWhatItNeeds(string required)
    {
        Script().ShouldContain(required);
    }

    [Fact]
    [Trait("AC", "FEAT-014/S9b")]
    public void Script_TheOnlyChangeListenerIsOnTheReducedMotionQuery()
    {
        var script = Script();

        var matches = ChangeListener().Matches(script);
        matches.Count.ShouldBe(1);
        script.ShouldContain("motion.addEventListener('change'");
        script.ShouldContain("const motion = window.matchMedia('(prefers-reduced-motion: reduce)');");
        script.ShouldContain("pointerType === 'touch'");
        script.ShouldContain("window.Blazor?.addEventListener?.('enhancedload', init);");
    }

    [Fact]
    [Trait("AC", "FEAT-014/S9b")]
    public void Stylesheet_MovesTheEarsByState_AndStopsMotionForThosePreferringIt()
    {
        var css = File.ReadAllText(Path.Combine(SourceTree.WebProject, "wwwroot", "css", "site.css")).ReplaceLineEndings("\n");

        css.ShouldContain(".dog[data-dog-state=covered] .dog-ear-left {\n  transform: rotate(-54deg);");
        css.ShouldContain(".dog[data-dog-state=covered] .dog-ear-right {\n  transform: rotate(54deg);");
        css.ShouldContain(".dog[data-dog-state=peek] .dog-ear-right {\n  transform: rotate(30deg);");
        css.ShouldContain("transition: transform 520ms cubic-bezier(.45, .05, .25, 1);");
        css.ShouldContain(".toggle[aria-pressed=true] {");
        css.ShouldContain("@media (prefers-reduced-motion: reduce)");
    }
}
