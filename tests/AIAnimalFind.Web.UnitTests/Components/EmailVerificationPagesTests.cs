using System.Security.Claims;
using System.Text.RegularExpressions;
using AIAnimalFind.Web.Auth;
using AIAnimalFind.Web.Components.Account;
using AIAnimalFind.Web.Components.Pages;
using AIAnimalFind.Web.UnitTests.TestSupport;
using Bunit;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace AIAnimalFind.Web.UnitTests.Components;

/// <summary>
/// The banner, the status page and the page that the e-mail link opens (FEAT-013 T13): who sees what, the fixed texts, the masked address, that a GET
/// changes nothing, and the markup of the forms. The antiforgery check itself belongs to the framework and is a manual check.
/// </summary>
public sealed class EmailVerificationPagesTests : WebTestContext
{
    private const string Address = "anna.k@example.com";
    private const string Token = "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA";

    private readonly Mock<ISessionVerificationRefresh> _refresh = new(MockBehavior.Strict);
    private readonly Mock<IAuthApiClient> _client = new(MockBehavior.Strict);

    public EmailVerificationPagesTests()
    {
        Services.AddSingleton(_refresh.Object);
        Services.AddSingleton(_client.Object);
        Services.AddSingleton<RedirectManager>();
        _refresh.Setup(r => r.NeedsSyncAsync(It.IsAny<HttpContext>(), It.IsAny<CancellationToken>())).ReturnsAsync(false);
    }

    private IRenderedComponent<TComponent> RenderAs<TComponent>(ClaimsPrincipal principal, string? query = null)
        where TComponent : IComponent
    {
        var http = new DefaultHttpContext { User = principal };
        if (query is not null)
        {
            Services.GetRequiredService<NavigationManager>().NavigateTo("/x?" + query);
        }

        return Render<TComponent>(parameters => parameters.AddCascadingValue(State(principal)).AddCascadingValue(http));
    }

    // ---- banner --------------------------------------------------------------------------------------------------------------

    [Fact]
    [Trait("AC", "FEAT-013/US-4/S1")]
    public void Banner_UnverifiedSignedInUser_SeesAStatusRegionWithWordsAndALink_NoDismiss()
    {
        var cut = Render<UnverifiedBanner>(p => p.AddCascadingValue(State(User())));

        var banner = cut.Find("[data-unverified-banner]");
        banner.GetAttribute("role").ShouldBe("status");
        banner.TextContent.ShouldContain("Verify your e-mail to publish listings and contact other users");
        cut.Find("a").GetAttribute("href").ShouldBe("/account/email-verification");
        cut.FindAll("button").ShouldBeEmpty("it cannot be dismissed");
        cut.FindAll("[aria-hidden=true]:not(svg.i)").ShouldBeEmpty("only the decorative mail icon is hidden from assistive technology");
    }

    [Theory]
    [InlineData("/account")]
    [InlineData("/Account")]
    [InlineData("/ACCOUNT/")]
    [InlineData("/account?saved=match-emails")]
    [InlineData("/account#top")]
    [InlineData("/account/email-verification")]
    [InlineData("/Account/Email-Verification/")]
    [InlineData("/account/email-verification?sent=1")]
    [Trait("AC", "FEAT-038/US-1")]
    public void Banner_OnTheAccountPageItself_IsHidden(string path)
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo(path);

        Render<UnverifiedBanner>(p => p.AddCascadingValue(State(User()))).FindAll("[data-unverified-banner]").ShouldBeEmpty();
    }

    [Theory]
    [InlineData("/account/delete")]
    [InlineData("/account/email-verification/x")]
    [InlineData("/account/email-verificationx")]
    [InlineData("/accounts")]
    [InlineData("/my/listings")]
    [InlineData("/")]
    [Trait("AC", "FEAT-038/US-1")]
    public void Banner_OnEveryOtherPage_IsStillShown(string path)
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo(path);

        Render<UnverifiedBanner>(p => p.AddCascadingValue(State(User()))).FindAll("[data-unverified-banner]").Count.ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-4/S5")]
    public void Banner_VerifiedUser_SeesNothing()
    {
        Render<UnverifiedBanner>(p => p.AddCascadingValue(State(VerifiedUser()))).FindAll("[data-unverified-banner]").ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-4/S5")]
    public void Banner_AnonymousVisitor_SeesNothing()
    {
        Render<UnverifiedBanner>(p => p.AddCascadingValue(State(Anonymous()))).FindAll("[data-unverified-banner]").ShouldBeEmpty();
        Render<UnverifiedBanner>().FindAll("[data-unverified-banner]").ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-4/S6")]
    public void Banner_ATicketWithoutTheClaim_CountsAsNotVerified()
    {
        var old = new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", "x"), new Claim("email", Address)], SessionCookie.Scheme));

        Render<UnverifiedBanner>(p => p.AddCascadingValue(State(old))).FindAll("[data-unverified-banner]").Count.ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-4/S1")]
    public void Layout_IncludesTheBannerOnEveryPage()
    {
        File.ReadAllText(Path.Combine(SourceTree.WebProject, "Components", "Layout", "MainLayout.razor")).ShouldContain("<UnverifiedBanner />");
    }

    // ---- status page ---------------------------------------------------------------------------------------------------------

    [Fact]
    [Trait("AC", "FEAT-013/US-3/S1")]
    public void Status_Unverified_ShowsTheMaskedAddress_AndTheResendButtonWithAntiforgery()
    {
        var cut = RenderAs<EmailVerification>(User(Address));

        cut.Find("h1").TextContent.ShouldBe("Verify your e-mail");
        cut.Find("[data-address]").TextContent.ShouldBe("Address: a***@example.com");
        cut.Markup.ShouldNotContain("anna.k");
        var form = cut.Find("form[data-resend]");
        form.GetAttribute("method").ShouldBe("post");
        form.GetAttribute("action").ShouldBe("/account/email-verification/resend");
        form.QuerySelector("input[name=__RequestVerificationToken]").ShouldNotBeNull();
        form.QuerySelector("button")!.TextContent.ShouldBe("Resend verification e-mail");
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-3/S6")]
    public void Status_Verified_SaysAlreadyVerified_WithoutAButton()
    {
        var cut = RenderAs<EmailVerification>(VerifiedUser(Address));

        cut.Find("[data-verified]").TextContent.ShouldBe("Already verified");
        cut.FindAll("form").ShouldBeEmpty();
        cut.FindAll("button").ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-1/S1")]
    public void Status_SentOne_SaysWeSentALinkToTheMaskedAddress()
    {
        var cut = RenderAs<EmailVerification>(User(Address), "sent=1");

        var message = cut.Find("[data-message]");
        message.TextContent.ShouldBe("We sent a verification link to a***@example.com");
        message.GetAttribute("role").ShouldBe("status");
        message.GetAttribute("tabindex").ShouldBe("-1");
        message.HasAttribute("autofocus").ShouldBeTrue("focus moves to the message");
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-1/S3")]
    public void Status_SentZero_SaysTheMailCouldNotBeSentNow_AsAnAlert()
    {
        var message = RenderAs<EmailVerification>(User(Address), "sent=0").Find("[data-message]");

        message.TextContent.ShouldBe("We could not send the mail now. Try again in a few minutes");
        message.GetAttribute("role").ShouldBe("alert");
    }

    [Theory]
    [Trait("AC", "FEAT-013/US-3/S1")]
    [InlineData("sent", "If your address needs verification, we sent a link")]
    [InlineData("cooldown", "Wait 60 seconds before requesting another link")]
    [InlineData("unavailable", "We could not send the mail now. Try again in a few minutes")]
    [InlineData("throttled", "Too many attempts. Please wait a minute and try again.")]
    public void Status_Results_ShowTheFixedTexts(string result, string expected)
    {
        RenderAs<EmailVerification>(User(Address), "result=" + result).Find("[data-message]").TextContent.ShouldBe(expected);
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-3/S3")]
    public void Status_HourlyLimit_ShowsWhenToRetry()
    {
        var until = new DateTimeOffset(2026, 11, 1, 12, 40, 0, TimeSpan.Zero).ToUnixTimeSeconds();

        var text = RenderAs<EmailVerification>(User(Address), $"result=hourly-limit&until={until}").Find("[data-message]").TextContent;

        text.ShouldContain("Try again after 12:40 UTC.");
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-3/S4")]
    public void Status_AnUnknownResultName_ShowsTheGenericRetryText_NeverTheQueryValue()
    {
        var cut = RenderAs<EmailVerification>(User(Address), "result=<script>alert(1)</script>");

        cut.Find("[data-message]").TextContent.ShouldBe("We could not send the mail now. Try again in a few minutes");
        cut.Markup.ShouldNotContain("<script>");
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-2/S1")]
    public void Status_WhenAuthSaysVerified_ButTheCookieDoesNot_GoesToTheSyncEndpoint()
    {
        _refresh.Setup(r => r.NeedsSyncAsync(It.IsAny<HttpContext>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);

        RenderAs<EmailVerification>(User(Address));

        new Uri(Services.GetRequiredService<NavigationManager>().Uri).PathAndQuery.ShouldBe("/account/email-verification/sync");
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-2/S1")]
    public void Status_ComingBackFromSync_NeverRedirectsToSyncAgain_AndNeverAsksAuth()
    {
        _refresh.Setup(r => r.NeedsSyncAsync(It.IsAny<HttpContext>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);

        var cut = RenderAs<EmailVerification>(User(Address), "synced=1");

        new Uri(Services.GetRequiredService<NavigationManager>().Uri).AbsolutePath.ShouldNotBe("/account/email-verification/sync");
        _refresh.Verify(r => r.NeedsSyncAsync(It.IsAny<HttpContext>(), It.IsAny<CancellationToken>()), Times.Never);
        cut.Find("[data-resend]").ShouldNotBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-2/S1")]
    public void Status_SyncedOtherThanOne_StillChecks()
    {
        _refresh.Setup(r => r.NeedsSyncAsync(It.IsAny<HttpContext>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);

        RenderAs<EmailVerification>(User(Address), "synced=0");

        new Uri(Services.GetRequiredService<NavigationManager>().Uri).AbsolutePath.ShouldBe("/account/email-verification/sync");
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-2/S1")]
    public void Status_AVerifiedCookie_NeverAsksAuth()
    {
        RenderAs<EmailVerification>(VerifiedUser(Address));

        _refresh.Verify(r => r.NeedsSyncAsync(It.IsAny<HttpContext>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-3/S6")]
    public void Status_RequiresASignedInUser()
    {
        typeof(EmailVerification).GetCustomAttributes(typeof(AuthorizeAttribute), true).ShouldNotBeEmpty();
        typeof(EmailVerification).GetCustomAttributes(typeof(RouteAttribute), true).Cast<RouteAttribute>().Select(r => r.Template).ShouldBe(["/account/email-verification"]);
    }

    // ---- the page of the link ---------------------------------------------------------------------------------------------

    [Fact]
    [Trait("AC", "FEAT-013/US-2/S6")]
    public void Verify_Get_ShowsOnlyTheButton_AndNeverCallsAuth()
    {
        var cut = RenderAs<VerifyEmail>(Anonymous(), "token=" + Token);

        cut.Find("form[data-confirm]").GetAttribute("action").ShouldBe("/verify-email/confirm");
        cut.Find("form[data-confirm]").GetAttribute("method").ShouldBe("post");
        cut.Find("form input[name=__RequestVerificationToken]").ShouldNotBeNull();
        cut.Find("input[name=token]").GetAttribute("value").ShouldBe(Token);
        cut.Find("button").TextContent.ShouldBe("Confirm my e-mail address");
        _client.VerifyNoOtherCalls();
        _refresh.VerifyNoOtherCalls();
    }

    private static string Normalised(string markup) =>
        Regex.Replace(Regex.Replace(markup, "name=\"token\" value=\"[^\"]*\"", "name=\"token\" value=\"\""), "<input type=\"hidden\" name=\"__RequestVerificationToken\"[^>]*>", string.Empty);

    [Theory]
    [Trait("AC", "FEAT-013/US-2/S6")]
    [Trait("AC", "FEAT-013/US-2/S4")]
    [InlineData("token=" + Token)]
    [InlineData("token=tampered")]
    [InlineData("token=")]
    [InlineData(null)]
    public void Verify_Get_LooksTheSameForEveryToken_OnlyTheHiddenValueDiffers(string? query)
    {
        var cut = RenderAs<VerifyEmail>(Anonymous(), query);
        var reference = RenderAs<VerifyEmail>(Anonymous());

        Normalised(cut.Markup).ShouldBe(Normalised(reference.Markup));
        cut.Markup.ShouldNotContain("anna");
    }

    [Theory]
    [Trait("AC", "FEAT-013/US-2/S1")]
    [InlineData("verified", "Your e-mail is verified")]
    [InlineData("already", "Already verified")]
    [InlineData("expired", "This link has expired")]
    [InlineData("no-longer-valid", "This link is no longer valid")]
    [InlineData("invalid", "This link is not valid")]
    public void Verify_Outcome_ShowsTheFixedMessage_NoForm(string result, string expected)
    {
        var cut = RenderAs<VerifyEmail>(Anonymous(), "result=" + result);

        cut.Find("[data-outcome]").TextContent.ShouldBe(expected);
        cut.FindAll("form").ShouldBeEmpty();
        cut.Find("[data-outcome]").HasAttribute("autofocus").ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-2/S2")]
    public void Verify_Expired_OffersResendOnlyWhenSignedIn()
    {
        var anonymous = RenderAs<VerifyEmail>(Anonymous(), "result=expired");
        var signedIn = RenderAs<VerifyEmail>(User(Address), "result=expired");

        anonymous.FindAll("[data-resend-link]").ShouldBeEmpty();
        anonymous.Find("[data-sign-in-hint]").TextContent.ShouldContain("Sign in to request a new link.");
        signedIn.Find("[data-resend-link]").GetAttribute("href").ShouldBe("/account/email-verification");
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-2/S1")]
    public void Verify_Verified_ForAVisitor_LeadsToSignIn_ForASignedInUser_ToTheAccount()
    {
        RenderAs<VerifyEmail>(Anonymous(), "result=verified").Find("a.button").GetAttribute("href").ShouldBe("/login");
        RenderAs<VerifyEmail>(VerifiedUser(Address), "result=verified").Find("a.button").GetAttribute("href").ShouldBe("/account");
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-2/S4")]
    public void Verify_NeverShowsAnAddress_AndIsOpenToEveryone()
    {
        var cut = RenderAs<VerifyEmail>(User(Address), "result=invalid");

        cut.Markup.ShouldNotContain("anna");
        cut.Markup.ShouldNotContain("@");
        typeof(VerifyEmail).GetCustomAttributes(typeof(AllowAnonymousAttribute), true).ShouldNotBeEmpty();
    }
}
