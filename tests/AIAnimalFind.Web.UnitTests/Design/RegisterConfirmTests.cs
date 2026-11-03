using System.Reflection;
using AIAnimalFind.Web.Auth;
using AIAnimalFind.Web.Components.Account;
using AIAnimalFind.Web.Components.Pages;
using AIAnimalFind.Web.UnitTests.TestSupport;
using Bunit;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace AIAnimalFind.Web.UnitTests.Design;

/// <summary>FEAT-014 slice 9: the second password box of Create account, checked in Web before Auth is called.</summary>
public sealed class RegisterConfirmTests : WebTestContext
{
    private const string Good = "Sunny-Meadow-42";

    private readonly Mock<ISignInService> _signIn = new();
    private readonly DefaultHttpContext _http = new();

    public RegisterConfirmTests()
    {
        Services.AddSingleton(_signIn.Object);
        Services.AddSingleton<RedirectManager>();
        _signIn.Setup(s => s.RegisterAndSignInAsync(It.IsAny<HttpContext>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SignInOutcome.Failed(AuthFailure.OfSummary(AuthFailureKind.Unavailable, UiText.Unavailable)));
    }

    private IRenderedComponent<Register> RenderRegister() => Render<Register>(p => p.AddCascadingValue(_http));

    private static async Task SubmitAsync(IRenderedComponent<Register> cut, string? email, string? password, string? confirm)
    {
        var input = typeof(Register).GetProperty("Input", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(cut.Instance).ShouldBeOfType<RegisterInput>();
        input.Email = email;
        input.Password = password;
        input.PasswordConfirm = confirm;
        await cut.Find("form").SubmitAsync();
    }

    private void VerifyNeverCalled() =>
        _signIn.Verify(s => s.RegisterAndSignInAsync(It.IsAny<HttpContext>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Never);

    [Fact]
    [Trait("AC", "FEAT-014/S9")]
    public void SecondBox_SitsUnderThePasswordAndItsRules_AndAboveTheButton()
    {
        var cut = RenderRegister();

        var order = cut.FindAll("input, button[type=submit], p.hint#password-rules").Select(e => string.IsNullOrEmpty(e.Id) ? e.LocalName : e.Id).ToList();
        order.IndexOf("password").ShouldBeLessThan(order.IndexOf("password-rules"));
        order.IndexOf("password-rules").ShouldBeLessThan(order.IndexOf("password-confirm"));
        order.IndexOf("password-confirm").ShouldBeLessThan(order.IndexOf("button"));

        var box = cut.Find("input#password-confirm");
        box.GetAttribute("type").ShouldBe("password");
        box.GetAttribute("name").ShouldBe("Input.PasswordConfirm");
        box.GetAttribute("autocomplete").ShouldBe("new-password");
        box.HasAttribute("value").ShouldBeFalse();
        box.HasAttribute("autofocus").ShouldBeFalse();
        cut.Find("label[for=password-confirm]").TextContent.ShouldBe("Enter your password again");
        cut.Find("button[data-password-toggle][aria-controls=password-confirm]").TextContent.ShouldBe("Show password");
    }

    [Fact]
    [Trait("AC", "FEAT-014/S9")]
    public async Task Different_ShowsTheMismatchAtTheSecondBoxAndInTheSummary_AndNeverCallsAuth()
    {
        var cut = RenderRegister();

        await SubmitAsync(cut, "anna.k@example.com", Good, Good + "x");

        VerifyNeverCalled();
        cut.Find("#password-confirm-error").TextContent.ShouldContain("The passwords do not match. Please enter both again.");
        cut.Find("#register-errors").TextContent.ShouldContain("The passwords do not match. Please enter both again.");
        cut.Find("#register-errors").TextContent.ShouldNotContain("Please correct the marked fields.");
        var box = cut.Find("input#password-confirm");
        box.GetAttribute("aria-invalid").ShouldBe("true");
        box.GetAttribute("aria-describedby").ShouldBe("register-errors password-confirm-error");
        cut.FindAll("input[autofocus]").Select(i => i.Id).ShouldBe(["password"]);
        cut.FindAll("input[type=password]").ShouldAllBe(i => !i.HasAttribute("value"));
        cut.Markup.ShouldNotContain(Good);
    }

    [Fact]
    [Trait("AC", "FEAT-014/S9")]
    public async Task SecondBoxEmpty_AsksForItAgain_AndNeverCallsAuth()
    {
        var cut = RenderRegister();

        await SubmitAsync(cut, "anna.k@example.com", Good, null);

        VerifyNeverCalled();
        cut.Find("#password-confirm-error").TextContent.ShouldContain("Enter your password again.");
        cut.Find("#register-errors").TextContent.ShouldContain("Enter your password again.");
        cut.FindAll("input[autofocus]").Select(i => i.Id).ShouldBe(["password"]);
    }

    [Fact]
    [Trait("AC", "FEAT-014/S9")]
    public async Task FirstBoxEmpty_SecondFilled_ShowsTheUsualPasswordMessage_NotAnErrorOnTheSecondBox()
    {
        var cut = RenderRegister();

        await SubmitAsync(cut, "anna.k@example.com", null, Good);

        VerifyNeverCalled();
        cut.Find("#password-error").TextContent.ShouldContain("Enter your password.");
        cut.FindAll("#password-confirm-error").ShouldBeEmpty();
        cut.Find("input#password-confirm").HasAttribute("aria-invalid").ShouldBeFalse();
        cut.Find("#register-errors").TextContent.ShouldContain("Please correct the marked fields.");
        cut.FindAll("input[autofocus]").Select(i => i.Id).ShouldBe(["password"]);
    }

    [Fact]
    [Trait("AC", "FEAT-014/S9")]
    public async Task EveryProblemShowsAtOnce_WithTheGeneralLineInTheSummary()
    {
        var cut = RenderRegister();

        await SubmitAsync(cut, "not-an-email", "short1", "other");

        VerifyNeverCalled();
        cut.Find("#email-error").TextContent.ShouldContain("Enter a valid email address.");
        cut.Find("#password-error").TextContent.ShouldContain("Password must be at least 10 characters.");
        cut.Find("#password-confirm-error").TextContent.ShouldContain("The passwords do not match. Please enter both again.");
        cut.Find("#register-errors").TextContent.ShouldContain("Please correct the marked fields.");
        cut.FindAll("input[autofocus]").Select(i => i.Id).ShouldBe(["email"]);
    }

    [Fact]
    [Trait("AC", "FEAT-014/S9")]
    public async Task Same_CallsAuthOnce_WithTheOnePassword()
    {
        var cut = RenderRegister();

        await SubmitAsync(cut, "anna.k@example.com", Good, Good);

        _signIn.Verify(s => s.RegisterAndSignInAsync(It.IsAny<HttpContext>(), "anna.k@example.com", Good, null, It.IsAny<CancellationToken>()), Times.Once);
        cut.Find("input#password-confirm").HasAttribute("value").ShouldBeFalse();
        cut.Find("input#password").HasAttribute("value").ShouldBeFalse();
        cut.Markup.ShouldNotContain(Good);
    }

    [Fact]
    [Trait("AC", "FEAT-014/S9")]
    public async Task BothEmpty_IsTheUsualPath_AuthIsAsked()
    {
        var cut = RenderRegister();

        await SubmitAsync(cut, "anna.k@example.com", null, null);

        _signIn.Verify(s => s.RegisterAndSignInAsync(It.IsAny<HttpContext>(), "anna.k@example.com", null, null, It.IsAny<CancellationToken>()), Times.Once);
        cut.FindAll("#password-confirm-error").ShouldBeEmpty();
    }

    [Theory]
    [Trait("AC", "FEAT-014/S9")]
    [InlineData("Sunny Meadow 42 ", "Sunny Meadow 42 ")]
    [InlineData("  Sunny-Meadow-42", "  Sunny-Meadow-42")]
    public async Task SpacesAreKeptExactly_SoAMatchGoesThroughAsTyped(string password, string confirm)
    {
        var cut = RenderRegister();

        await SubmitAsync(cut, "anna.k@example.com", password, confirm);

        _signIn.Verify(s => s.RegisterAndSignInAsync(It.IsAny<HttpContext>(), "anna.k@example.com", password, null, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [Trait("AC", "FEAT-014/S9")]
    [InlineData("Sunny-Meadow-42", "sunny-meadow-42")]
    [InlineData("Sunny-Meadow-42", "Sunny-Meadow-42 ")]
    [InlineData("Sunny-Meadow-42", " Sunny-Meadow-42")]
    public async Task TheComparisonIsOrdinalAndExact_NoTrimmingNoCaseFolding(string password, string confirm)
    {
        var cut = RenderRegister();

        await SubmitAsync(cut, "anna.k@example.com", password, confirm);

        VerifyNeverCalled();
        cut.Find("#password-confirm-error").TextContent.ShouldContain("do not match");
    }

    [Theory]
    [Trait("AC", "FEAT-014/S9")]
    [InlineData(null, null, PasswordConfirmation.Same)]
    [InlineData("", null, PasswordConfirmation.Same)]
    [InlineData("a", "a", PasswordConfirmation.Same)]
    [InlineData("a", "", PasswordConfirmation.ConfirmMissing)]
    [InlineData("a", null, PasswordConfirmation.ConfirmMissing)]
    [InlineData("a", "b", PasswordConfirmation.Different)]
    [InlineData("", "b", PasswordConfirmation.PasswordMissing)]
    [InlineData(null, "b", PasswordConfirmation.PasswordMissing)]
    public void Check_FollowsTheTable(string? password, string? confirm, PasswordConfirmation expected)
    {
        PasswordConfirmationCheck.Check(password, confirm).ShouldBe(expected);
    }

    [Fact]
    [Trait("AC", "FEAT-014/S9")]
    public void TheConfirmation_NeverReachesAuthOrALog()
    {
        // The service keeps one password: its signature has no place for a second value.
        typeof(ISignInService).GetMethod(nameof(ISignInService.RegisterAndSignInAsync))!.GetParameters().Select(p => p.Name).ShouldBe(
            ["httpContext", "email", "password", "returnUrl", "cancellationToken"]);

        var page = File.ReadAllText(Path.Combine(SourceTree.WebProject, "Components", "Pages", "Register.razor"));
        page.ShouldNotContain("ILogger");
        page.ShouldNotContain("Logger");
        page.ShouldNotContain("LogInformation");
        page.ShouldContain("RegisterAndSignInAsync(HttpContext, _input.Email, password, returnUrl: null");
        page.ShouldNotContain("PasswordConfirm,");
        page.ShouldContain("_input.PasswordConfirm = null;");
    }
}
