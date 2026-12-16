using AIAnimalFind.Web.Auth;
using AIAnimalFind.Web.Components.Layout;
using AIAnimalFind.Web.Components.Pages;
using AIAnimalFind.Web.UnitTests.TestSupport;
using Bunit;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;

namespace AIAnimalFind.Web.UnitTests.Components;

/// <summary>FEAT-035, slice 8: the cat under the lamp - three states, the rules of the "Try again" link, the shipped picture.</summary>
public sealed class LostSceneTests : WebTestContext
{
    public LostSceneTests()
    {
        Services.AddSingleton<ILogger<Error>>(new FakeLogger<Error>());
    }

    private sealed class ReExecute(string original) : IStatusCodeReExecuteFeature
    {
        public string OriginalPathBase { get; set; } = string.Empty;

        public string OriginalPath { get; set; } = original;

        public string? OriginalQueryString { get; set; } = "?token=SECRET";

        public int OriginalStatusCode { get; set; }

        public Microsoft.AspNetCore.Http.Endpoint? Endpoint => null;

        public Microsoft.AspNetCore.Routing.RouteValueDictionary? RouteValues => null;
    }

    private static DefaultHttpContext Http(int status, string original = "/account", string method = "GET")
    {
        var context = new DefaultHttpContext();
        context.Response.StatusCode = status;
        context.Request.Method = method;
        context.Features.Set<IStatusCodeReExecuteFeature>(new ReExecute(original));
        return context;
    }

    [Theory]
    [Trait("AC", "FEAT-035/US-6")]
    [InlineData(LostScene.LostKind.NotFound, "Page not found", "We looked everywhere, but this page has run away. The address may be wrong or old.", "Browse listings")]
    [InlineData(LostScene.LostKind.Gone, "This listing is no longer active", "The pet may already be home. Have a look at the other listings.", "Browse listings")]
    [InlineData(LostScene.LostKind.Error, "Something went wrong", "It is not you, it is us. Please try again in a moment.", "Try again")]
    public void TheThreeStates_HaveTheirOwnTexts_OneH1_AndNoInlineStyleOrPictureText(LostScene.LostKind kind, string heading, string lead, string firstButton)
    {
        var cut = Render<LostScene>(p => p.Add(c => c.Kind, kind).Add(c => c.RetryPath, "/account"));

        cut.FindAll("h1").Count.ShouldBe(1);
        cut.Find("h1").TextContent.ShouldBe(heading);
        cut.Find(".lost-in p").TextContent.ShouldBe(lead);
        var buttons = cut.FindAll(".lost-btns a.button");
        buttons[0].TextContent.ShouldBe(firstButton);
        buttons[^1].TextContent.ShouldBe("Go to the home page");
        buttons[^1].GetAttribute("href").ShouldBe("/");
        cut.Markup.ShouldNotContain("style=");
        cut.FindAll("img, svg, [alt]").ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-035/US-6")]
    public void TheErrorState_WithoutASafePath_HasNoTryAgainButton()
    {
        var cut = Render<LostScene>(p => p.Add(c => c.Kind, LostScene.LostKind.Error));

        cut.FindAll("a[data-try-again]").ShouldBeEmpty();
        cut.FindAll(".lost-btns a.button").Count.ShouldBe(1);
    }

    [Theory]
    [Trait("AC", "FEAT-035/US-6")]
    [InlineData(404, "Page not found")]
    [InlineData(200, "Page not found")]
    [InlineData(410, "This listing is no longer active")]
    [InlineData(500, "Something went wrong")]
    [InlineData(403, "Something went wrong")]
    public void TheNotFoundPage_ChoosesTheStateByTheStatus(int status, string heading)
    {
        Render<NotFound>(p => p.AddCascadingValue(Http(status))).Find("h1").TextContent.ShouldBe(heading);
    }

    [Fact]
    [Trait("AC", "FEAT-035/US-6")]
    public void TheNotFoundPage_NeverEchoesTheOriginalPath_AndTheLinkIsThePathAloneForAGet()
    {
        var cut = Render<NotFound>(p => p.AddCascadingValue(Http(500, "/listings/5f0c2b7e-3a41-4d6f-9c1e-2b8a7d4e6f10")));

        cut.Find("a[data-try-again]").GetAttribute("href").ShouldBe("/listings/5f0c2b7e-3a41-4d6f-9c1e-2b8a7d4e6f10");
        cut.Find(".lost-stage").TextContent.ShouldNotContain("5f0c2b7e");
        cut.Markup.ShouldNotContain("SECRET");

        var missing = Render<NotFound>(p => p.AddCascadingValue(Http(404, "/some/old/address")));
        missing.Markup.ShouldNotContain("some/old/address");
        missing.FindAll("a[data-try-again]").ShouldBeEmpty();
    }

    [Theory]
    [Trait("AC", "FEAT-035/US-6")]
    [InlineData("/account", "GET", "/account")]
    [InlineData("/account", "HEAD", "/account")]
    [InlineData("/account", "POST", null)]
    [InlineData("/account", "DELETE", null)]
    [InlineData("//evil.example", "GET", null)]
    [InlineData("https://evil.example/", "GET", null)]
    [InlineData("/%2F%2Fevil.example", "GET", null)]
    [InlineData("/account?next=https://evil.example", "GET", null)]
    [InlineData("/account#x", "GET", null)]
    [InlineData("/verify-email", "GET", null)]
    [InlineData("/VERIFY-EMAIL/x", "GET", null)]
    [InlineData("/login", "GET", null)]
    [InlineData("/not-found", "GET", null)]
    [InlineData("/error", "GET", null)]
    [InlineData("", "GET", null)]
    public void SafeRetryPath_OnlyAGetToASafeInAppPathWithoutAQuery(string original, string method, string? expected)
    {
        LostScene.SafeRetryPath(Http(500, original, method)).ShouldBe(expected);
    }

    [Fact]
    [Trait("AC", "FEAT-035/US-6")]
    public void SafeRetryPath_WithoutAnyFeature_OrWithoutAContext_IsNull()
    {
        LostScene.SafeRetryPath(null).ShouldBeNull();
        var bare = new DefaultHttpContext();
        bare.Request.Method = "GET";
        LostScene.SafeRetryPath(bare).ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-035/US-6")]
    public void TheCatPicture_IsShipped_SelfContained_AndOnlyABackground()
    {
        var svg = File.ReadAllText(Path.Combine(SourceTree.WebProject, "wwwroot", "img", "cat-lamp.svg"));
        svg.ShouldNotContain("href=");
        svg.ShouldNotContain("<script");

        var css = File.ReadAllText(Path.Combine(SourceTree.WebProject, "wwwroot", "css", "site.css")).Replace("\r\n", "\n", StringComparison.Ordinal);
        css.ShouldContain("url(\"../img/cat-lamp.svg\")");
        css.ShouldContain(".lost-stage :focus-visible {\n  outline-color: var(--focus-on-ink);");
        css.ShouldContain("main.page-bleed:has(.lost-stage) {\n  display: flex;\n  flex-direction: column;\n  padding-bottom: 0;");
        css.ShouldContain("bottom 64px");
    }

    [Fact]
    [Trait("AC", "FEAT-035/US-6")]
    public void TheErrorPage_IsTheSameScene_InTheSmallCityLayout()
    {
        typeof(Error).GetCustomAttributes(typeof(Microsoft.AspNetCore.Components.LayoutAttribute), false).Cast<Microsoft.AspNetCore.Components.LayoutAttribute>().Single().LayoutType.ShouldBe(typeof(NotFoundLayout));
    }
}
