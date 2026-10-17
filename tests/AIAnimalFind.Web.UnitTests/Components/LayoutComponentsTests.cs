using AIAnimalFind.Web.Components.Account;
using AIAnimalFind.Web.Components.Layout;
using AIAnimalFind.Web.UnitTests.TestSupport;
using Bunit;

namespace AIAnimalFind.Web.UnitTests.Components;

public sealed class SiteHeaderTests : WebTestContext
{
    private IRenderedComponent<SiteHeader> RenderHeader(System.Security.Claims.ClaimsPrincipal principal) =>
        Render<SiteHeader>(parameters => parameters.AddCascadingValue(State(principal)));

    [Fact]
    [Trait("AC", "FEAT-004/US-5/S3")]
    public void Render_Anonymous_ShowsBrowseSignInAndCreateAccountOnly()
    {
        var cut = RenderHeader(Anonymous());

        cut.FindAll("a").Select(a => (a.TextContent, a.GetAttribute("href"))).ShouldBe(
            [("AIAnimalFind", "/"), ("Browse", "/listings"), ("Sign in", "/login"), ("Create account", "/register")]);
        cut.FindAll(".email").ShouldBeEmpty();
        cut.FindAll(".roles").ShouldBeEmpty();
        cut.FindAll("form").ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-5/S3")]
    public void Render_WithoutAuthenticationState_IsTheAnonymousHeader()
    {
        var cut = Render<SiteHeader>();

        cut.Markup.ShouldContain("Create account");
        cut.FindAll(".email").ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-5/S1")]
    public void Render_User_ShowsEmailWithTitleRoleAndSignOut()
    {
        var cut = RenderHeader(User("anna.k@example.com", "User"));

        var email = cut.Find(".email");
        email.TextContent.ShouldBe("anna.k@example.com");
        email.GetAttribute("title").ShouldBe("anna.k@example.com");
        cut.FindAll(".roles li").Select(li => li.TextContent).ShouldBe(["User"]);
        cut.Find("button").TextContent.ShouldBe("Sign out");
        cut.FindAll("a").Select(a => a.GetAttribute("href")).ShouldNotContain("/admin");
        cut.FindAll("a").Select(a => a.GetAttribute("href")).ShouldNotContain("/login");
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-5/S2")]
    [Trait("AC", "FEAT-004/US-6/S3")]
    public void Render_UserAndAdmin_ListsBothRolesAndShowsTheAdminLink()
    {
        var cut = RenderHeader(User("anna.k@example.com", "User", "Admin"));

        cut.FindAll(".roles li").Select(li => li.TextContent).ShouldBe(["User", "Admin"]);
        cut.FindAll("a").Single(a => a.TextContent == "Admin").GetAttribute("href").ShouldBe("/admin");
    }

    [Theory]
    [Trait("AC", "FEAT-004/US-6/S4")]
    [InlineData("User")]
    [InlineData("Moderator")]
    [InlineData("User,Moderator")]
    public void Render_NonAdminRoles_ShowNoAdminLink(string roles)
    {
        var cut = RenderHeader(User("anna.k@example.com", roles.Split(',')));

        cut.FindAll("a").ShouldNotContain(a => a.TextContent == "Admin" || a.GetAttribute("href") == "/admin");
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-8/S4")]
    public void Render_EmailWithMarkup_IsEncodedNeverRendered()
    {
        var cut = RenderHeader(User("<script>alert(1)</script>@e.com", "User"));

        cut.FindAll("script").ShouldBeEmpty();
        cut.Markup.ShouldContain("&lt;script&gt;");
        cut.Find(".email").InnerHtml.ShouldContain("&lt;script&gt;");
        cut.Find(".email").TextContent.ShouldBe("<script>alert(1)</script>@e.com");
        cut.Find(".email").GetAttribute("title").ShouldBe("<script>alert(1)</script>@e.com");
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-5/S4")]
    public void Render_User_PutsNoSubjectSessionIdOrTokenIntoTheMarkup()
    {
        var principal = User("anna.k@example.com", "User");

        var cut = RenderHeader(principal);

        cut.Markup.ShouldNotContain("3f2c1a5e");
        cut.Markup.ShouldNotContain("sid-test");
        cut.Markup.ShouldNotContain("eyJ");
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-4/S8")]
    public void Render_User_SignOutIsAPostFormWithAnAntiforgeryField()
    {
        var cut = RenderHeader(User());

        var form = cut.Find("form");
        form.GetAttribute("method").ShouldBe("post");
        form.GetAttribute("action").ShouldBe("/account/logout");
        var field = form.QuerySelector("input[type=hidden]");
        field.ShouldNotBeNull();
        field.GetAttribute("name").ShouldBe("__RequestVerificationToken");
        field.GetAttribute("value").ShouldBe(FakeAntiforgeryStateProvider.TokenValue);
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-5/S1")]
    public void Render_Menu_IsANativeDetailsDisclosureWithANamedSummary()
    {
        var cut = RenderHeader(Anonymous());

        cut.Find("nav").GetAttribute("aria-label").ShouldBe("Main");
        cut.Find("details.menu > summary").TextContent.ShouldBe("Menu");
        cut.Find("details.menu").HasAttribute("open").ShouldBeFalse();
    }
}

public sealed class PasswordInputTests : WebTestContext
{
    [Fact]
    [Trait("AC", "FEAT-004/US-1/S2")]
    public void Render_HasLabelTypeNameAutocompleteAndNoValue()
    {
        var cut = Render<PasswordInput>(p => p
            .Add(x => x.Id, "password")
            .Add(x => x.Name, "Input.Password")
            .Add(x => x.AutoComplete, "new-password"));

        var input = cut.Find("input");
        input.GetAttribute("type").ShouldBe("password");
        input.GetAttribute("name").ShouldBe("Input.Password");
        input.GetAttribute("id").ShouldBe("password");
        input.GetAttribute("autocomplete").ShouldBe("new-password");
        input.HasAttribute("value").ShouldBeFalse();
        input.HasAttribute("aria-invalid").ShouldBeFalse();
        cut.Find("label").GetAttribute("for").ShouldBe("password");
        cut.Find("label").TextContent.ShouldBe("Password");
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-2/S2")]
    public void Render_ToggleButton_IsAButtonHiddenUntilScriptEnablesIt()
    {
        var cut = Render<PasswordInput>(p => p.Add(x => x.Id, "password"));

        var toggle = cut.Find("button");
        toggle.GetAttribute("type").ShouldBe("button");
        toggle.HasAttribute("hidden").ShouldBeTrue();
        toggle.GetAttribute("aria-pressed").ShouldBe("false");
        toggle.GetAttribute("aria-controls").ShouldBe("password");
        toggle.TextContent.ShouldBe("Show password");
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-1/S2")]
    public void Render_WithRulesText_DescribesTheInputByIt()
    {
        var cut = Render<PasswordInput>(p => p
            .Add(x => x.Id, "password")
            .Add(x => x.Describes, "password-rules")
            .AddChildContent("<p id=\"password-rules\">rules</p>"));

        cut.Find("input").GetAttribute("aria-describedby").ShouldBe("password-rules");
        cut.Find("#password-rules").TextContent.ShouldBe("rules");
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-1/S3")]
    [Trait("AC", "FEAT-004/US-7/S3")]
    public void Render_WithError_MarksInvalidShowsTheMessageAndLinksIt()
    {
        var cut = Render<PasswordInput>(p => p
            .Add(x => x.Id, "password")
            .Add(x => x.Describes, "password-rules")
            .Add(x => x.Error, "Password needs at least one digit.")
            .Add(x => x.Autofocus, true));

        var input = cut.Find("input");
        input.GetAttribute("aria-invalid").ShouldBe("true");
        input.GetAttribute("aria-describedby").ShouldBe("password-rules password-error");
        input.HasAttribute("autofocus").ShouldBeTrue();
        cut.Find("#password-error").TextContent.ShouldContain("Password needs at least one digit.");
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-1/S5")]
    public void Render_NeverEchoesAnyValue_EvenWhenErrorsAreShown()
    {
        var cut = Render<PasswordInput>(p => p.Add(x => x.Id, "password").Add(x => x.Error, "x"));

        cut.Markup.ShouldNotContain("value=");
    }
}

public sealed class ErrorSummaryTests : WebTestContext
{
    [Fact]
    [Trait("AC", "FEAT-004/US-7/S3")]
    public void Render_Messages_AreInAnAlertRegion()
    {
        var cut = Render<ErrorSummary>(p => p.Add(x => x.Messages, ["Invalid email or password."]).Add(x => x.Id, "form-errors"));

        var alert = cut.Find("[role=alert]");
        alert.GetAttribute("id").ShouldBe("form-errors");
        alert.TextContent.ShouldContain("Invalid email or password.");
        alert.TextContent.ShouldContain("Error:");
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-7/S3")]
    public void Render_NoMessages_RendersNothing()
    {
        Render<ErrorSummary>().Markup.Trim().ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-7/S3")]
    public void FieldMessage_WithText_IsTaggedAsAnErrorNotOnlyByColour()
    {
        var cut = Render<FieldMessage>(p => p.Add(x => x.Id, "email-error").Add(x => x.Message, "Enter your email address."));

        cut.Find("#email-error").TextContent.ShouldBe("Error: Enter your email address.");
        Render<FieldMessage>(p => p.Add(x => x.Id, "x")).Markup.Trim().ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-5/S1")]
    public void SkipLink_PointsAtTheMainRegion()
    {
        var cut = Render<SkipLink>();

        cut.Find("a").GetAttribute("href").ShouldBe("#main");
        cut.Find("a").TextContent.ShouldBe("Skip to main content");
    }
}
