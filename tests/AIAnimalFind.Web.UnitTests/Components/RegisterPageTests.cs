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

public sealed class RegisterPageTests : WebTestContext
{
    private readonly Mock<ISignInService> _signIn = new();
    private readonly DefaultHttpContext _http = new();

    public RegisterPageTests()
    {
        Services.AddSingleton(_signIn.Object);
        Services.AddSingleton<RedirectManager>();
    }

    private IRenderedComponent<Register> RenderRegister(DefaultHttpContext? http = null) =>
        Render<Register>(parameters => parameters.AddCascadingValue(http ?? _http));

    private static void SetInput(IRenderedComponent<Register> cut, string? email, string? password)
    {
        var input = typeof(Register).GetProperty("Input", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(cut.Instance).ShouldBeOfType<RegisterInput>();
        input.Email = email;
        input.Password = password;
        input.PasswordConfirm = password;
    }

    private void SetupOutcome(SignInOutcome outcome) =>
        _signIn.Setup(s => s.RegisterAndSignInAsync(It.IsAny<HttpContext>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(outcome);

    private static async Task SubmitAsync(IRenderedComponent<Register> cut, string? email = "anna.k@example.com", string? password = "Sunny-Meadow-42")
    {
        SetInput(cut, email, password);
        await cut.Find("form").SubmitAsync();
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-1/S2")]
    public void Render_ShowsThePasswordRulesLinkedToTheField()
    {
        var cut = RenderRegister();

        cut.FindAll("h1").Select(h => h.TextContent).ShouldBe(["Create account"]);
        var rules = cut.Find("#password-rules");
        rules.TextContent.ShouldBe("10 to 128 characters, at least one letter and one digit, must not be the same as your email");
        var password = cut.Find("input#password");
        password.GetAttribute("aria-describedby").ShouldBe("password-rules");
        password.GetAttribute("autocomplete").ShouldBe("new-password");
        password.GetAttribute("type").ShouldBe("password");
        cut.Find("input#email").GetAttribute("autocomplete").ShouldBe("email");
        cut.Find("label[for=email]").TextContent.ShouldBe("Email");
        cut.Find("label[for=password]").TextContent.ShouldBe("Password");
        cut.Find("label[for=password-confirm]").TextContent.ShouldBe("Enter your password again");
        var confirm = cut.Find("input#password-confirm");
        confirm.GetAttribute("type").ShouldBe("password");
        confirm.GetAttribute("name").ShouldBe("Input.PasswordConfirm");
        confirm.GetAttribute("autocomplete").ShouldBe("new-password");
        confirm.HasAttribute("value").ShouldBeFalse();
        cut.Find("button[type=submit]").TextContent.ShouldBe("Create account");
        cut.Find("a[href='/login']").TextContent.ShouldBe("Sign in");
        _signIn.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-1/S7")]
    public void Render_Form_HasTheDoubleSubmitHook()
    {
        RenderRegister().Find("form").HasAttribute("data-submit-once").ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-1/S8")]
    public void Render_SignedIn_RedirectsToTheProtectedPage()
    {
        RenderRegister(new DefaultHttpContext { User = User() });

        new Uri(Services.GetRequiredService<NavigationManager>().Uri).PathAndQuery.ShouldBe("/account");
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-1/S1")]
    public async Task Submit_Success_RedirectsAndPassesTheValuesWithoutAReturnUrl()
    {
        SetupOutcome(new SignInOutcome.Succeeded("/account"));
        var cut = RenderRegister();

        await SubmitAsync(cut);

        _signIn.Verify(s => s.RegisterAndSignInAsync(_http, "anna.k@example.com", "Sunny-Meadow-42", null, It.IsAny<CancellationToken>()), Times.Once);
        new Uri(Services.GetRequiredService<NavigationManager>().Uri).PathAndQuery.ShouldBe("/account");
    }

    [Theory]
    [Trait("AC", "FEAT-004/US-1/S3")]
    [Trait("AC", "FEAT-004/US-7/S3")]
    [InlineData("email", "Enter a valid email address.")]
    [InlineData("password", "Password needs at least one digit.")]
    public async Task Submit_FieldError_ShowsTheMessageNextToTheFieldWithAriaAndFocus(string field, string message)
    {
        SetupOutcome(new SignInOutcome.Failed(AuthFailure.OfFields(new Dictionary<string, string> { [field] = message })));
        var cut = RenderRegister();

        await SubmitAsync(cut, "anna.k@", "onlylettersnodigit");

        var input = cut.Find($"input#{field}");
        input.GetAttribute("aria-invalid").ShouldBe("true");
        input.HasAttribute("autofocus").ShouldBeTrue();
        input.GetAttribute("aria-describedby")!.ShouldContain($"{field}-error");
        cut.Find($"#{field}-error").TextContent.ShouldContain(message);
        cut.FindAll("input[autofocus]").Select(i => i.Id).ShouldBe([field]);
        cut.Find("input#password").HasAttribute("value").ShouldBeFalse();
        cut.Find("input#password-confirm").HasAttribute("value").ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-1/S3")]
    public async Task Submit_PasswordErrorKeepsTheRulesTextDescribingTheField()
    {
        SetupOutcome(new SignInOutcome.Failed(AuthFailure.OfFields(new Dictionary<string, string> { ["password"] = UiText.PasswordTooShort })));
        var cut = RenderRegister();

        await SubmitAsync(cut, password: "Short1");

        cut.Find("input#password").GetAttribute("aria-describedby").ShouldBe("password-rules password-error");
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-1/S4")]
    public async Task Submit_ServerFieldErrorsAndSummary_ShowBoth()
    {
        var failure = new AuthFailure(
            AuthFailureKind.Validation,
            UiText.BadRequest,
            new Dictionary<string, string> { ["email"] = UiText.EmailRequired });
        SetupOutcome(new SignInOutcome.Failed(failure));
        var cut = RenderRegister();

        await SubmitAsync(cut);

        cut.Find("[role=alert]").TextContent.ShouldContain("We could not read your request. Please try again.");
        cut.Find("#email-error").TextContent.ShouldContain("Enter your email address.");
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-1/S5")]
    public async Task Submit_Duplicate_ShowsTheMessageWithASignInLinkAndAnEmptyPassword()
    {
        SetupOutcome(new SignInOutcome.Failed(AuthFailure.OfSummary(AuthFailureKind.Conflict, UiText.AccountExists)));
        var cut = RenderRegister();

        await SubmitAsync(cut, "ANNA.K@example.com", "Sunny-Meadow-42");

        cut.Find("[role=alert]").TextContent.ShouldContain("An account with this email already exists.");
        cut.FindAll("a[href='/login']").Count.ShouldBeGreaterThanOrEqualTo(1);
        cut.Find(".conflict-links a").TextContent.ShouldBe("Sign in");
        cut.Find("input#password").HasAttribute("value").ShouldBeFalse();
        cut.Find("input#password-confirm").HasAttribute("value").ShouldBeFalse();
        cut.Markup.ShouldNotContain("Sunny-Meadow-42");
        cut.Find("input#email").GetAttribute("aria-describedby").ShouldBe("register-errors");
        cut.FindAll("input[autofocus]").Select(i => i.Id).ShouldBe(["email"]);
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-1/S6")]
    public async Task Submit_Throttled_ShowsTheThirtyMinuteTextAndDisablesTheButton()
    {
        SetupOutcome(new SignInOutcome.Failed(AuthFailure.OfSummary(
            AuthFailureKind.Throttled, "Too many sign-up attempts. Try again in 30 minutes.", TimeSpan.FromSeconds(1800))));
        var cut = RenderRegister();

        await SubmitAsync(cut);

        cut.Find("[role=alert]").TextContent.ShouldContain("Too many sign-up attempts. Try again in 30 minutes.");
        var button = cut.Find("button[type=submit]");
        button.HasAttribute("disabled").ShouldBeTrue();
        button.GetAttribute("data-retry-after").ShouldBe("1800");
        button.GetAttribute("data-wait-text").ShouldBe("You can try again in 30 minutes.");
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-1/S6")]
    public async Task Submit_AuthUnavailable_ShowsTheCalmMessage()
    {
        SetupOutcome(new SignInOutcome.Failed(AuthFailure.OfSummary(AuthFailureKind.Unavailable, UiText.Unavailable)));
        var cut = RenderRegister();

        await SubmitAsync(cut);

        cut.Find("[role=alert]").TextContent.ShouldContain("Sign-in is temporarily unavailable. Please try again in a moment.");
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-1/S8")]
    public async Task Submit_CreatedButSignInFailed_ShowsTheNoticeAndTheSignInFormWithTheEmail()
    {
        SetupOutcome(new SignInOutcome.AccountCreatedPleaseSignIn("anna.k@example.com"));
        var cut = RenderRegister();

        await SubmitAsync(cut);

        cut.Find("p.notice").TextContent.ShouldBe("Your account was created. Please sign in.");
        cut.FindAll("form").Count.ShouldBe(1);
        var form = cut.Find("form");
        form.GetAttribute("action").ShouldBe("/login");
        form.GetAttribute("method").ShouldBe("post");
        cut.Find("input#email").GetAttribute("value").ShouldBe("anna.k@example.com");
        cut.Find("input#password").HasAttribute("value").ShouldBeFalse();
        cut.Find("input#password").GetAttribute("autocomplete").ShouldBe("current-password");
        cut.Markup.ShouldNotContain("Sunny-Meadow-42");
        Services.GetRequiredService<NavigationManager>().Uri.ShouldNotContain("anna");
    }

    [Fact]
    [Trait("AC", "FEAT-004/US-1/S1")]
    public async Task Submit_WithoutHttpContext_DoesNothing()
    {
        var cut = Render<Register>();

        await cut.Find("form").SubmitAsync();

        _signIn.VerifyNoOtherCalls();
    }
}
