using System.Reflection;
using AIAnimalFind.Web.Auth;
using AIAnimalFind.Web.Components.Account;
using AIAnimalFind.Web.Components.Pages;
using AIAnimalFind.Web.UnitTests.TestSupport;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace AIAnimalFind.Web.UnitTests.Components;

/// <summary>The Google area of /login and /register: the button component, and where the pages put it.</summary>
public sealed class GoogleSignInButtonTests : WebTestContext
{
    private readonly Mock<ISignInService> _signIn = new();
    private readonly DefaultHttpContext _http = new();

    public GoogleSignInButtonTests()
    {
        Services.AddSingleton(_signIn.Object);
        Services.AddSingleton<RedirectManager>();
    }

    private IRenderedComponent<GoogleSignInButton> RenderButton(string? returnUrl = null, string path = "/login")
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo(path);
        return Render<GoogleSignInButton>(parameters => parameters.Add(x => x.ReturnUrl, returnUrl));
    }

    private IRenderedComponent<Login> RenderLogin(string uri = "/login")
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo(uri);
        return Render<Login>(parameters => parameters.AddCascadingValue(_http));
    }

    private IRenderedComponent<Register> RenderRegister()
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo("/register");
        return Render<Register>(parameters => parameters.AddCascadingValue(_http));
    }

    // ---- the component ----

    [Fact]
    [Trait("AC", "FEAT-004/US-3/S9")]
    public void Render_GoogleDisabled_RendersNothingAndLoadsNoScript()
    {
        var cut = RenderButton();

        cut.Markup.Trim().ShouldBeEmpty();
        cut.FindAll("script").ShouldBeEmpty();
        cut.Markup.ShouldNotContain("google", Case.Insensitive);
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-3/S1")]
    public void Render_GoogleEnabled_CarriesOnlyPublicValuesAndTheAntiforgeryTokenInDataAttributes()
    {
        SetGoogle(enabled: true);

        var cut = RenderButton();

        var area = cut.Find("section[data-google-signin]");
        area.GetAttribute("data-client-id").ShouldBe(TestGoogleClientId);
        area.GetAttribute("data-endpoint").ShouldBe("/account/google");
        area.GetAttribute("data-csrf-token").ShouldBe(FakeAntiforgeryStateProvider.TokenValue);
        area.GetAttribute("data-csrf-header").ShouldBe("X-CSRF-TOKEN");
        area.GetAttribute("data-error-text").ShouldBe(UiText.Unavailable);
        area.GetAttribute("data-unavailable-text").ShouldBe("Google sign-in is not available right now.");
        area.HasAttribute("data-return-url").ShouldBeFalse();
        area.HasAttribute("hidden").ShouldBeTrue("the area stays hidden until the script runs");
        area.GetAttribute("aria-label").ShouldBe("Sign in with Google");
        cut.Find("[data-google-button]").ShouldNotBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-3/S3")]
    [Trait("AC", "FEAT-004/US-8/S6")]
    public void Render_GoogleEnabled_NeverPutsTheVerifierOrAnIdTokenIntoTheMarkup()
    {
        SetGoogle(enabled: true);

        var cut = RenderButton("/admin");

        foreach (var element in cut.FindAll("*"))
        {
            element.Attributes.Select(a => a.Name).ShouldNotContain(
                name => name.Contains("nonce", StringComparison.OrdinalIgnoreCase) || name.Contains("verifier", StringComparison.OrdinalIgnoreCase) || name.Contains("idtoken", StringComparison.OrdinalIgnoreCase),
                element.LocalName);
            element.Attributes.Where(a => a.Name != "data-csrf-token").Select(a => a.Value).ShouldNotContain(value => value.StartsWith("eyJ", StringComparison.Ordinal));
        }

        cut.FindAll("input").ShouldBeEmpty("no hidden field either");
        cut.Markup.ShouldNotContain("verifier", Case.Insensitive);
        cut.Markup.ShouldNotContain("nonce", Case.Insensitive);
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-3/S4")]
    public void Render_GoogleEnabled_ShowsTheStaticLinkNoteUnderTheButtonExactly()
    {
        SetGoogle(enabled: true);

        var cut = RenderButton();

        var note = cut.Find("p[data-google-note]");
        note.TextContent.ShouldBe("If you already have a password account with this Gmail address, signing in with Google links it and your password stops working.");
        note.TextContent.ShouldBe(UiText.GoogleLinkNote);
        var children = cut.Find("section").Children.Select(c => c.LocalName + (c.HasAttribute("data-google-button") ? "#button" : string.Empty)).ToList();
        children.IndexOf("div#button").ShouldBeLessThan(children.IndexOf("p"), "the note comes after the button");
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-3/S9")]
    public void Render_GoogleEnabled_HasAnEmptyPoliteLiveRegionForErrorsAndNotAvailable()
    {
        SetGoogle(enabled: true);

        var status = RenderButton().Find("[data-google-status]");

        status.GetAttribute("role").ShouldBe("status");
        status.GetAttribute("aria-live").ShouldBe("polite");
        status.TextContent.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-3/S1")]
    [Trait("AC", "FEAT-004/US-8/S4")]
    public void Render_GoogleEnabled_LoadsOnlyOneModuleScriptFromTheJsFolderAndNoInlineCode()
    {
        SetGoogle(enabled: true);

        var cut = RenderButton();

        var script = cut.FindAll("script").ShouldHaveSingleItem();
        script.GetAttribute("type").ShouldBe("module");
        script.GetAttribute("src").ShouldBe("/js/google-signin.js");
        script.TextContent.ShouldBeEmpty();
        cut.Markup.ShouldNotContain("accounts.google.com", Case.Insensitive);
        cut.FindAll("[style]").ShouldBeEmpty();
        cut.FindAll("*").SelectMany(e => e.Attributes).ShouldNotContain(a => a.Name.StartsWith("on", StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [Trait("AC", "FEAT-004/US-2/S6")]
    [InlineData("/admin", "/admin")]
    [InlineData("/account?x=1", "/account?x=1")]
    [InlineData("https://evil.example/x", null)]
    [InlineData("//evil.example", null)]
    [InlineData("javascript:alert(1)", null)]
    [InlineData("/login", null)]
    [InlineData("/account/google", null)]
    [InlineData("", null)]
    public void Render_ReturnUrl_IsHandedToTheScriptOnlyWhenThePolicyAcceptsIt(string returnUrl, string? expected)
    {
        SetGoogle(enabled: true);

        var area = RenderButton(returnUrl).Find("section[data-google-signin]");

        area.GetAttribute("data-return-url").ShouldBe(expected);
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-8/S4")]
    public void Render_ClientId_IsAttributeEncoded()
    {
        SetGoogle(enabled: true, clientId: "x\"><script>alert(1)</script>");

        var cut = RenderButton();

        cut.FindAll("script").Count.ShouldBe(1, "only the module script, never one injected through the client id");
        cut.Find("section").GetAttribute("data-client-id").ShouldBe("x\"><script>alert(1)</script>");
    }

    [Theory]
    [Trait("AC", "FEAT-004/US-3/S9")]
    [Trait("AC", "FEAT-004/BR-10")]
    [InlineData("/login/")]
    [InlineData("/login/x")]
    [InlineData("/")]
    [InlineData("/account")]
    [InlineData("/loginx")]
    public void Render_PathWithoutTheGoogleCspProfile_RendersNothingAndLoadsNoScript(string path)
    {
        SetGoogle(enabled: true);

        var cut = RenderButton(path: path);

        cut.Markup.Trim().ShouldBeEmpty();
        cut.FindAll("script").ShouldBeEmpty();
    }

    [Theory]
    [Trait("AC", "FEAT-004/BR-10")]
    [InlineData("/LOGIN")]
    [InlineData("/register?x=1")]
    [InlineData("/login?returnUrl=%2Fadmin#top")]
    public void Render_ProfilePathInOtherCaseOrWithQuery_RendersTheArea(string path)
    {
        SetGoogle(enabled: true);

        RenderButton(path: path).FindAll("[data-google-signin]").ShouldHaveSingleItem();
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-3/S1")]
    public void Render_NoAntiforgeryToken_StillRendersWithoutTheAttribute()
    {
        SetGoogle(enabled: true);
        Services.AddSingleton<AntiforgeryStateProvider, NoTokenProvider>();

        RenderButton().Find("section").HasAttribute("data-csrf-token").ShouldBeFalse();
    }

    // ---- the pages ----

    [Fact]
    [Trait("AC", "FEAT-004/US-3/S9")]
    public void LoginPage_GoogleOff_ShowsNoHintAboutAGoogleButtonThatIsNotThere()
    {
        SetGoogle(enabled: false);

        var cut = RenderLogin();

        cut.FindAll("[data-google-signin]").ShouldBeEmpty();
        cut.Markup.ShouldNotContain(UiText.GoogleHint);
        cut.Find("a[href='/register']").TextContent.ShouldBe("Create account");
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-3/S9")]
    public void LoginPage_GoogleOnButThePathHasNoGoogleProfile_ShowsNeitherTheButtonNorTheHint()
    {
        SetGoogle(enabled: true);

        var cut = RenderLogin("/login/");

        cut.FindAll("[data-google-signin]").ShouldBeEmpty();
        cut.Markup.ShouldNotContain(UiText.GoogleHint);
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-3/S1")]
    public void LoginPage_GoogleEnabled_ShowsTheButtonAreaBelowThePasswordFormWithTheNote()
    {
        SetGoogle(enabled: true);

        var cut = RenderLogin();

        cut.FindAll("[data-google-signin]").ShouldHaveSingleItem();
        cut.Find("p[data-google-note]").TextContent.ShouldBe(UiText.GoogleLinkNote);
        cut.FindAll("h1").Count.ShouldBe(1);
        cut.Find("[data-google-signin]").GetAttribute("data-return-url").ShouldBeNull();
        var order = cut.Markup;
        order.IndexOf("<form", StringComparison.Ordinal).ShouldBeLessThan(order.IndexOf("data-google-signin", StringComparison.Ordinal));
        cut.Find("p.hint:not([data-google-note])").TextContent.ShouldBe(UiText.GoogleHint);
        cut.Find("p.hint:not([data-google-note])").TextContent.ShouldBe("Signed up with Google? Use the Google button instead.");
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-3/S1")]
    public void LoginPage_GoogleEnabled_PassesTheValidatedReturnUrlOn()
    {
        SetGoogle(enabled: true);

        RenderLogin("/login?returnUrl=%2Fadmin").Find("[data-google-signin]").GetAttribute("data-return-url").ShouldBe("/admin");
        RenderLogin("/login?returnUrl=https%3A%2F%2Fevil.example").Find("[data-google-signin]").HasAttribute("data-return-url").ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-3/S9")]
    public void LoginPage_GoogleDisabled_HasNoGoogleAreaAndNoScript()
    {
        var cut = RenderLogin();

        cut.FindAll("[data-google-signin]").ShouldBeEmpty();
        cut.FindAll("script").ShouldBeEmpty();
        cut.Markup.ShouldNotContain(UiText.GoogleLinkNote);
        cut.Find("form").ShouldNotBeNull("the password form is unaffected");
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-3/S1")]
    public void RegisterPage_GoogleEnabled_ShowsTheButtonAreaWithTheNote()
    {
        SetGoogle(enabled: true);

        var cut = RenderRegister();

        cut.FindAll("[data-google-signin]").ShouldHaveSingleItem();
        cut.Find("p[data-google-note]").TextContent.ShouldBe(UiText.GoogleLinkNote);
        cut.Find("form").GetAttribute("method").ShouldBe("post");
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-3/S9")]
    public void RegisterPage_GoogleDisabled_HasNoGoogleAreaAndNoScript()
    {
        var cut = RenderRegister();

        cut.FindAll("[data-google-signin]").ShouldBeEmpty();
        cut.FindAll("script").ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-1/S5")]
    public async Task RegisterPage_Duplicate_GoogleEnabled_OffersASignInWithGoogleLink()
    {
        SetGoogle(enabled: true);
        _signIn.Setup(s => s.RegisterAndSignInAsync(It.IsAny<HttpContext>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SignInOutcome.Failed(AuthFailure.OfSummary(AuthFailureKind.Conflict, UiText.AccountExists)));
        var cut = RenderRegister();
        SetInput(cut, "anna.k@example.com", "Sunny-Meadow-42");

        await cut.Find("form").SubmitAsync();

        cut.FindAll(".conflict-links a").Select(a => a.TextContent).ShouldBe(["Sign in", "Sign in with Google"]);
        cut.FindAll(".conflict-links a").Select(a => a.GetAttribute("href")).ShouldBe(["/login", "/login"]);
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-1/S5")]
    public async Task RegisterPage_Duplicate_GoogleDisabled_HasOnlyTheSignInLink()
    {
        _signIn.Setup(s => s.RegisterAndSignInAsync(It.IsAny<HttpContext>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SignInOutcome.Failed(AuthFailure.OfSummary(AuthFailureKind.Conflict, UiText.AccountExists)));
        var cut = RenderRegister();
        SetInput(cut, "anna.k@example.com", "Sunny-Meadow-42");

        await cut.Find("form").SubmitAsync();

        cut.FindAll(".conflict-links a").Select(a => a.TextContent).ShouldBe(["Sign in"]);
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-3/S1")]
    public async Task RegisterPage_AccountCreatedButNotSignedIn_ShowsTheLoginFormWithoutASecondGoogleArea()
    {
        SetGoogle(enabled: true);
        _signIn.Setup(s => s.RegisterAndSignInAsync(It.IsAny<HttpContext>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SignInOutcome.AccountCreatedPleaseSignIn("anna.k@example.com"));
        var cut = RenderRegister();
        SetInput(cut, "anna.k@example.com", "Sunny-Meadow-42");

        await cut.Find("form").SubmitAsync();

        cut.FindAll("[data-google-signin]").ShouldBeEmpty();
        cut.Find("form").GetAttribute("action").ShouldBe("/login");
    }

    private static void SetInput(IRenderedComponent<Register> cut, string? email, string? password)
    {
        var input = typeof(Register).GetProperty("Input", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(cut.Instance).ShouldBeOfType<RegisterInput>();
        input.Email = email;
        input.Password = password;
        input.PasswordConfirm = password;
    }

    private sealed class NoTokenProvider : AntiforgeryStateProvider
    {
        public override AntiforgeryRequestToken? GetAntiforgeryToken() => null;
    }
}
