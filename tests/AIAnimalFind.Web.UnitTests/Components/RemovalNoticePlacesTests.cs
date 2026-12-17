using System.Security.Claims;
using AIAnimalFind.Web.Auth;
using AIAnimalFind.Web.Components.Account;
using AIAnimalFind.Web.Components.Pages;
using AIAnimalFind.Web.Main;
using AIAnimalFind.Web.UnitTests.TestSupport;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Moq;
using AccountPage = AIAnimalFind.Web.Components.Pages.Account;

namespace AIAnimalFind.Web.UnitTests.Components;

/// <summary>The days left in every place that shows them (FEAT-040, 02-architecture 2.7): one sentence, from <c>RemovalNotice.For</c>, never for a verified person.</summary>
public sealed class RemovalNoticePlacesTests : WebTestContext
{
    private static readonly Guid _id = Guid.Parse("3f2c1a5e-7a0b-4c53-9f38-5f6c7a1d2b10");
    private static readonly DateTimeOffset _now = new(2026, 12, 17, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset _due = _now.AddDays(5).AddHours(1);

    private readonly Mock<ISessionVerificationRefresh> _refresh = new(MockBehavior.Strict);
    private readonly DefaultHttpContext _http = new();

    public RemovalNoticePlacesTests()
    {
        Services.AddSingleton<TimeProvider>(new FakeTimeProvider(_now));
        Services.AddSingleton(_refresh.Object);
        Services.AddSingleton<RedirectManager>();
        Services.AddSingleton(Mock.Of<ISignInService>());
        _refresh.Setup(r => r.NeedsSyncAsync(It.IsAny<HttpContext>(), It.IsAny<CancellationToken>())).ReturnsAsync(false);
    }

    private static string Expected(DateTimeOffset? due) => RemovalNotice.For(due, _now)!;

    private static ClaimsPrincipal Unverified(DateTimeOffset? due) =>
        SessionTicketFactory.CreatePrincipal(new AuthMe(_id, "anna.k@example.com", ["User"], false, due), "sid-test-0123456789ab");

    private static ClaimsPrincipal Verified(DateTimeOffset? due) =>
        SessionTicketFactory.CreatePrincipal(new AuthMe(_id, "anna.k@example.com", ["User"], true, due), "sid-test-0123456789ab");

    private IRenderedComponent<AccountPage> Account(ClaimsPrincipal user) =>
        Render<AccountPage>(p => p.AddCascadingValue(State(user)).AddCascadingValue(_http));

    private IRenderedComponent<TComponent> Page<TComponent>(ClaimsPrincipal user, string? query = null)
        where TComponent : IComponent
    {
        if (query is not null)
        {
            Services.GetRequiredService<NavigationManager>().NavigateTo("/x?" + query);
        }

        return Render<TComponent>(p => p.AddCascadingValue(State(user)).AddCascadingValue(new DefaultHttpContext { User = user }));
    }

    // --- /account ------------------------------------------------------------------------------------------------------------

    [Fact]
    [Trait("AC", "FEAT-040/US-3/S1")]
    public void TagCard_AndFirstSheet_ShowTheSameSentence()
    {
        var cut = Account(Unverified(_due));

        cut.Find("p.ac-removal").TextContent.ShouldBe(Expected(_due));
        cut.Find("[data-row=verify] [data-removal-notice]").TextContent.ShouldBe(Expected(_due));
        Expected(_due).ShouldBe("Account will be deleted in 6 days (after 22 December 2026, 13:00 UTC) unless you verify your e-mail.");
        cut.Find("a[data-account-status]").GetAttribute("href").ShouldBe("/account/email-verification");
        cut.Find("[data-row=verify] a.button").GetAttribute("href").ShouldBe("/account/email-verification");
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-3/S7")]
    public void Account_Verified_ShowsNoSentence_EvenWithAnOldMomentInTheModel()
    {
        var cut = Account(Verified(_due));

        cut.FindAll("p.ac-removal").ShouldBeEmpty();
        cut.FindAll("[data-removal-notice]").ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-3/S8")]
    public void Account_NoMoment_IsAsToday_NoNumber()
    {
        var cut = Account(Unverified(null));

        cut.FindAll("p.ac-removal").ShouldBeEmpty();
        cut.Find("a[data-account-status]").TextContent.Trim().ShouldBe("E-mail not verified");
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-3/S3")]
    public void Account_DueMoment_SaysDue_AndLastDaySaysLessThanADay()
    {
        Account(Unverified(_now.AddHours(-3))).Find("p.ac-removal").TextContent.ShouldBe(Expected(_now.AddHours(-3)));
        Account(Unverified(_now.AddHours(5))).Find("p.ac-removal").TextContent.ShouldStartWith("Less than a day left");
    }

    // --- the banner ----------------------------------------------------------------------------------------------------------

    [Fact]
    [Trait("AC", "FEAT-040/US-3/S4")]
    public void Banner_HasTheOldLeadIn_TheSentence_AndTheLink_InThatOrder()
    {
        var cut = Page<UnverifiedBanner>(Unverified(_due));

        var text = cut.Find("[data-unverified-banner] p").TextContent;
        text.ShouldStartWith("Verify your e-mail to publish listings and contact other users. " + Expected(_due));
        text.ShouldEndWith("Verify now");
        cut.Find("[data-unverified-banner]").GetAttribute("role").ShouldBe("status");
        cut.Find("[data-removal-notice]").TextContent.ShouldBe(Expected(_due));
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-3/S4")]
    public void Banner_WithoutAMoment_IsTheOldText()
    {
        Page<UnverifiedBanner>(Unverified(null)).Find("[data-unverified-banner] p").TextContent
            .ShouldBe("Verify your e-mail to publish listings and contact other users. Verify now");
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-3/S7")]
    public void Banner_Verified_HasNothing()
    {
        Page<UnverifiedBanner>(Verified(_due)).FindAll("[data-unverified-banner]").ShouldBeEmpty();
    }

    // --- the verification page -----------------------------------------------------------------------------------------------

    [Theory]
    [Trait("AC", "FEAT-040/US-3/S5")]
    [Trait("AC", "FEAT-040/US-3/S6")]
    [InlineData(null)]
    [InlineData("sent=1")]
    [InlineData("sent=0")]
    public void VerificationPage_ShowsTheSameSentence_AboveTheMessageAndTheForm(string? query)
    {
        var cut = Page<EmailVerification>(Unverified(_due), query);

        var notice = cut.Find("p.notice.notice-warn[data-removal-notice]");
        notice.TextContent.ShouldBe(Expected(_due));
        cut.Markup.IndexOf("data-removal-notice", StringComparison.Ordinal).ShouldBeLessThan(cut.Markup.IndexOf("data-resend", StringComparison.Ordinal));
        cut.Find("[data-address]").TextContent.ShouldNotContain("anna.k@example.com");
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-3/S7")]
    public void VerificationPage_Verified_ShowsNoSentence()
    {
        Page<EmailVerification>(Verified(_due)).FindAll("[data-removal-notice]").ShouldBeEmpty();
    }

    // --- /register -----------------------------------------------------------------------------------------------------------

    [Fact]
    [Trait("AC", "FEAT-040/US-4/S1")]
    public void Register_ShowsTheHintUnderTheButton_WithTheNumberOfTheSetting()
    {
        SetRemovalPeriod(5);

        var cut = Render<Register>(p => p.AddCascadingValue(_http));

        cut.Find("[data-removal-hint]").TextContent.ShouldBe("After registering with a password, verify your e-mail within 5 days or the account is deleted.");
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-4/S4")]
    public void Register_WithTheRuleNotTold_HasNoHint()
    {
        SetRemovalPeriod(0);

        Render<Register>(p => p.AddCascadingValue(_http)).FindAll("[data-removal-hint]").ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-4/S1")]
    public async Task Register_WhenTheSignInAfterRegisteringFailed_ReminderIsBelowTheExistingNotice()
    {
        var signIn = new Mock<ISignInService>();
        signIn.Setup(s => s.RegisterAndSignInAsync(It.IsAny<HttpContext>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SignInOutcome.AccountCreatedPleaseSignIn("anna.k@example.com"));
        Services.AddSingleton(signIn.Object);
        var cut = Render<Register>(p => p.AddCascadingValue(_http));
        var input = typeof(Register).GetProperty("Input", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(cut.Instance).ShouldBeOfType<RegisterInput>();
        input.Email = "anna.k@example.com";
        input.Password = "Sunny-Meadow-42";
        input.PasswordConfirm = "Sunny-Meadow-42";

        await cut.Find("form").SubmitAsync();

        cut.Find("[data-removal-reminder]").TextContent.ShouldBe("Verify your e-mail within 7 days or the account is deleted.");
        cut.Markup.IndexOf("Your account was created", StringComparison.Ordinal).ShouldBeLessThan(cut.Markup.IndexOf("data-removal-reminder", StringComparison.Ordinal));
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-3/S9")]
    public void NothingIsRenderedAsRawMarkup_AndNoInlineStyleIsAdded()
    {
        var cut = Account(Unverified(_due));

        cut.Find("p.ac-removal").InnerHtml.ShouldNotContain("<");
        cut.Markup.ShouldNotContain("style=");
    }
}
