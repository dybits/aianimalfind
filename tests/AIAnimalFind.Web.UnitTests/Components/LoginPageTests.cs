using System.Reflection;
using AIAnimalFind.Web.Auth;
using AIAnimalFind.Web.Components.Account;
using AIAnimalFind.Web.Components.Pages;
using AIAnimalFind.Web.UnitTests.TestSupport;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace AIAnimalFind.Web.UnitTests.Components;

public sealed class LoginPageTests : WebTestContext
{
    private readonly Mock<ISignInService> _signIn = new();
    private readonly DefaultHttpContext _http = new();

    public LoginPageTests()
    {
        Services.AddSingleton(_signIn.Object);
        Services.AddSingleton<RedirectManager>();
    }

    private IRenderedComponent<Login> RenderLogin(string uri = "/login", DefaultHttpContext? http = null)
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo(uri);
        var context = http ?? _http;
        return Render<Login>(parameters => parameters.AddCascadingValue(context));
    }

    private static void SetInput(IRenderedComponent<LoginForm> form, string? email, string? password)
    {
        var input = typeof(LoginForm).GetProperty("Input", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(form.Instance).ShouldBeOfType<LoginInput>();
        input.Email = email;
        input.Password = password;
    }

    private static DefaultHttpContext SignedInHttp()
    {
        var http = new DefaultHttpContext { User = User() };
        return http;
    }

    private void SetupOutcome(SignInOutcome outcome) =>
        _signIn.Setup(s => s.SignInWithPasswordAsync(It.IsAny<HttpContext>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(outcome);

    private static async Task SubmitAsync(IRenderedComponent<Login> cut, string? email = "anna.k@example.com", string? password = "Sunny-Meadow-42")
    {
        var form = cut.FindComponent<LoginForm>();
        SetInput(form, email, password);
        await cut.Find("form").SubmitAsync();
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-2/S3")]
    public void Render_AnonymousGoogleOff_ShowsTheFormWithLabelsAutocompleteAndNoGoogleHint()
    {
        var cut = RenderLogin();

        cut.FindAll("h1").Select(h => h.TextContent).ShouldBe(["Sign in"]);
        cut.Find("label[for=email]").TextContent.ShouldBe("Email");
        var email = cut.Find("input#email");
        email.GetAttribute("name").ShouldBe("Input.Email");
        email.GetAttribute("type").ShouldBe("email");
        email.GetAttribute("autocomplete").ShouldBe("email");
        cut.Find("label[for=password]").TextContent.ShouldBe("Password");
        var password = cut.Find("input#password");
        password.GetAttribute("type").ShouldBe("password");
        password.GetAttribute("autocomplete").ShouldBe("current-password");
        password.GetAttribute("name").ShouldBe("Input.Password");
        cut.Find("form").GetAttribute("method").ShouldBe("post");
        cut.Find("button[type=submit]").TextContent.ShouldBe("Sign in");
        cut.FindAll("p.hint").ShouldBeEmpty();
        cut.Markup.ShouldNotContain("Use the Google button");
        cut.Find("a[href='/register']").TextContent.ShouldBe("Create account");
        cut.Markup.ShouldNotContain("forgot", Case.Insensitive);
        _signIn.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-2/S3")]
    public void Render_Form_HasNoRequestToAuthOnLoadAndNoEchoedValues()
    {
        var cut = RenderLogin();

        cut.Find("input#email").HasAttribute("value").ShouldBeFalse();
        cut.Find("input#password").HasAttribute("value").ShouldBeFalse();
        cut.FindAll("[role=alert]").ShouldBeEmpty();
        _signIn.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-1/S8")]
    public void Render_SignedIn_RedirectsToTheDefaultPage()
    {
        RenderLogin(http: SignedInHttp());

        Services.GetRequiredService<NavigationManager>().Uri.ShouldEndWith("/account");
    }

    [Theory]
    [Trait("AC", "FEAT-004/US-2/S1")]
    [Trait("AC", "FEAT-004/US-2/S6")]
    [InlineData("/login?returnUrl=%2Fadmin", "/admin")]
    [InlineData("/login?returnUrl=https%3A%2F%2Fevil.example%2Fx", "/account")]
    [InlineData("/login?returnUrl=%2F%2Fevil.example", "/account")]
    [InlineData("/login?returnUrl=javascript%3Aalert(1)", "/account")]
    [InlineData("/login", "/account")]
    public void Render_SignedInWithReturnUrl_RedirectsOnlyToSafePaths(string uri, string expectedPath)
    {
        RenderLogin(uri, SignedInHttp());

        new Uri(Services.GetRequiredService<NavigationManager>().Uri).PathAndQuery.ShouldBe(expectedPath);
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-4/S3")]
    public void Render_SessionEndedReason_ShowsTheFixedMessage()
    {
        var cut = RenderLogin("/login?reason=session-ended&returnUrl=%2Faccount");

        cut.Find("p.notice").TextContent.ShouldBe("Your session has ended. Please sign in again.");
    }

    [Theory]
    [Trait("AC", "FEAT-004/US-4/S3")]
    [InlineData("/login?reason=something-else")]
    [InlineData("/login?reason=%3Cscript%3Ealert(1)%3C%2Fscript%3E")]
    [InlineData("/login?reason=")]
    public void Render_AnyOtherReason_ShowsNothingAndNeverEchoesIt(string uri)
    {
        var cut = RenderLogin(uri);

        cut.FindAll("p.notice").ShouldBeEmpty();
        cut.Markup.ShouldNotContain("something-else");
        cut.FindAll("script").ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-2/S1")]
    public async Task Submit_Success_RedirectsToTheOutcomeUrlAndPassesTheValuesToTheService()
    {
        SetupOutcome(new SignInOutcome.Succeeded("/admin"));
        var cut = RenderLogin("/login?returnUrl=%2Fadmin");

        await SubmitAsync(cut);

        _signIn.Verify(s => s.SignInWithPasswordAsync(_http, "anna.k@example.com", "Sunny-Meadow-42", "/admin", It.IsAny<CancellationToken>()), Times.Once);
        new Uri(Services.GetRequiredService<NavigationManager>().Uri).PathAndQuery.ShouldBe("/admin");
    }

    [Theory]
    [Trait("AC", "FEAT-004/US-2/S4")]
    [Trait("AC", "FEAT-004/US-7/S3")]
    [InlineData("email", "Enter your email address.", "email")]
    [InlineData("password", "Enter your password.", "password")]
    public async Task Submit_FieldError_ShowsTheMessageNextToTheFieldWithAriaAndFocus(string field, string message, string focused)
    {
        SetupOutcome(new SignInOutcome.Failed(AuthFailure.OfFields(new Dictionary<string, string> { [field] = message })));
        var cut = RenderLogin();

        await SubmitAsync(cut, email: null, password: null);

        var input = cut.Find($"input#{field}");
        input.GetAttribute("aria-invalid").ShouldBe("true");
        input.GetAttribute("aria-describedby").ShouldBe($"{field}-error");
        input.HasAttribute("autofocus").ShouldBeTrue();
        cut.Find($"#{field}-error").TextContent.ShouldContain(message);
        cut.FindAll("input[autofocus]").Select(i => i.Id).ShouldBe([focused]);
        cut.FindAll("[role=alert]").ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-2/S4")]
    public async Task Submit_BothFieldsInvalid_FocusesTheFirstInvalidField()
    {
        SetupOutcome(new SignInOutcome.Failed(AuthFailure.OfFields(new Dictionary<string, string>
        {
            ["email"] = UiText.EmailRequired,
            ["password"] = UiText.PasswordRequired,
        })));
        var cut = RenderLogin();

        await SubmitAsync(cut, null, null);

        cut.FindAll("input[autofocus]").Select(i => i.Id).ShouldBe(["email"]);
        cut.FindAll(".field-error").Count.ShouldBe(2);
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-2/S2")]
    public async Task Submit_InvalidCredentials_ShowsOneMessageClearsThePasswordAndFocusesEmail()
    {
        SetupOutcome(new SignInOutcome.Failed(AuthFailure.OfSummary(AuthFailureKind.InvalidCredentials, UiText.InvalidCredentials)));
        var cut = RenderLogin();

        await SubmitAsync(cut, "anna.k@example.com", "Wrong-Password-1");

        cut.Find("[role=alert]").TextContent.ShouldContain("Invalid email or password.");
        cut.Find("input#email").GetAttribute("value").ShouldBe("anna.k@example.com");
        cut.Find("input#password").HasAttribute("value").ShouldBeFalse();
        cut.Markup.ShouldNotContain("Wrong-Password-1");
        // The focused field names the summary, so the message is read when focus lands there.
        cut.Find("input#email").GetAttribute("aria-describedby").ShouldBe("login-errors");
        cut.Find("input#password").GetAttribute("aria-describedby").ShouldBe("login-errors");
        cut.FindAll("input[autofocus]").Select(i => i.Id).ShouldBe(["email"]);
        cut.FindAll(".field-error").ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-2/S5")]
    public async Task Submit_TooManyRequests_DisablesTheButtonWithACountdownHook()
    {
        SetupOutcome(new SignInOutcome.Failed(AuthFailure.OfSummary(AuthFailureKind.Throttled, "Too many attempts. Try again in 45 seconds.", TimeSpan.FromSeconds(45))));
        var cut = RenderLogin();

        await SubmitAsync(cut);

        cut.Find("[role=alert]").TextContent.ShouldContain("Too many attempts. Try again in 45 seconds.");
        var button = cut.Find("button[type=submit]");
        button.HasAttribute("disabled").ShouldBeTrue();
        button.GetAttribute("data-retry-after").ShouldBe("45");
        button.GetAttribute("data-wait-text").ShouldBe("You can try again in 45 seconds.");
        button.GetAttribute("data-ready-text").ShouldBe("You can try again now.");
        cut.Find("[data-retry-timer]").GetAttribute("aria-hidden").ShouldBe("true");
        var status = cut.Find("[data-retry-status]");
        status.GetAttribute("aria-live").ShouldBe("polite");
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-2/S5")]
    public void Render_Normal_HasNoDisabledButtonAndNoCountdown()
    {
        var cut = RenderLogin();

        var button = cut.Find("button[type=submit]");
        button.HasAttribute("disabled").ShouldBeFalse();
        button.HasAttribute("data-retry-after").ShouldBeFalse();
        cut.FindAll("[data-retry-timer]").ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-2/S7")]
    public async Task Submit_AuthUnavailable_ShowsTheCalmMessageOnly()
    {
        SetupOutcome(new SignInOutcome.Failed(AuthFailure.OfSummary(AuthFailureKind.Unavailable, UiText.Unavailable)));
        var cut = RenderLogin();

        await SubmitAsync(cut);

        cut.Find("[role=alert]").TextContent.ShouldContain("Sign-in is temporarily unavailable. Please try again in a moment.");
        cut.FindAll("input[autofocus]").ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-1/S7")]
    public void Render_Form_HasTheDoubleSubmitHook()
    {
        RenderLogin().Find("form").HasAttribute("data-submit-once").ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-2/S1")]
    public void LoginForm_WithAnActionAndInitialEmail_PostsThereWithTheEmailPrefilled()
    {
        _http.Items.Clear();
        var cut = Render<LoginForm>(parameters => parameters
            .AddCascadingValue(_http)
            .Add(p => p.Action, "/login")
            .Add(p => p.InitialEmail, "anna.k@example.com"));

        cut.Find("form").GetAttribute("action").ShouldBe("/login");
        cut.Find("input#email").GetAttribute("value").ShouldBe("anna.k@example.com");
        cut.Find("input#password").HasAttribute("value").ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-2/S1")]
    public async Task Submit_WithoutHttpContext_DoesNothing()
    {
        var cut = Render<LoginForm>();

        await cut.Find("form").SubmitAsync();

        _signIn.VerifyNoOtherCalls();
    }
}
