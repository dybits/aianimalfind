using System.Security.Claims;
using AIAnimalFind.Web.Auth;
using AIAnimalFind.Web.Components.Pages;
using AIAnimalFind.Web.UnitTests.TestSupport;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace AIAnimalFind.Web.UnitTests.Design;

/// <summary>FEAT-014 slice 10: the two verification pages in the centred card, with the notice classes by outcome.</summary>
public sealed class VerificationDesignTests : WebTestContext
{
    private const string Address = "anna.k@example.com";

    private readonly Mock<ISessionVerificationRefresh> _refresh = new(MockBehavior.Strict);

    public VerificationDesignTests()
    {
        Services.AddSingleton(_refresh.Object);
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

    [Fact]
    [Trait("AC", "FEAT-014/S10")]
    public void Status_IsACenteredCard_WithTheMailIconAndTheOneH1_AndTheBigResendButton()
    {
        var cut = RenderAs<EmailVerification>(User(Address));

        var card = cut.Find("div.auth-stage > div.verify-card");
        card.QuerySelector(".verify-icon svg")!.GetAttribute("aria-hidden").ShouldBe("true");
        cut.FindAll("h1").Count.ShouldBe(1);
        card.QuerySelector("p.lead[data-address]")!.TextContent.ShouldBe("Address: a***@example.com");
        card.QuerySelector("form[data-resend] button.button.button-block")!.TextContent.ShouldBe("Resend verification e-mail");
        cut.FindAll("a").ShouldBeEmpty("the next-step link was declined: no link is added to this page");
    }

    [Theory]
    [Trait("AC", "FEAT-014/S10")]
    [InlineData("sent=1", "notice-ok", "status")]
    [InlineData("sent=0", "notice-error", "alert")]
    [InlineData("result=sent", "notice-ok", "status")]
    [InlineData("result=already", "notice-ok", "status")]
    [InlineData("result=cooldown", "notice-warn", "alert")]
    [InlineData("result=hourly-limit", "notice-warn", "alert")]
    [InlineData("result=throttled", "notice-error", "alert")]
    [InlineData("result=unavailable", "notice-error", "alert")]
    [InlineData("result=anything-else", "notice-error", "alert")]
    public void Status_MessagesUseTheNoticeClassOfTheirOutcome_AndKeepTheirHooks(string query, string expectedClass, string role)
    {
        var message = RenderAs<EmailVerification>(User(Address), query).Find("p.notice#verification-message[data-message]");

        message.ClassList.ShouldContain(expectedClass);
        message.GetAttribute("role").ShouldBe(role);
        message.GetAttribute("tabindex").ShouldBe("-1");
        message.HasAttribute("autofocus").ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-014/S10")]
    public void Status_AlreadyVerified_IsAGoodNews_WithTheAccountButton()
    {
        var cut = RenderAs<EmailVerification>(VerifiedUser(Address));

        cut.Find("p.notice.notice-ok[data-verified]").TextContent.ShouldBe("Already verified");
        cut.Find("a.button.secondary").GetAttribute("href").ShouldBe("/account");
    }

    [Fact]
    [Trait("AC", "FEAT-014/S10")]
    public void ConfirmPage_IsTheSameCard_WithTheBigConfirmButton()
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo("/verify-email?token=AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA");
        var cut = Render<VerifyEmail>(p => p.AddCascadingValue(new DefaultHttpContext()));

        cut.Find("div.auth-stage > div.verify-card h1").TextContent.ShouldBe("Confirm your e-mail address");
        cut.Find("form[data-confirm] button.button.button-block").TextContent.ShouldBe("Confirm my e-mail address");
        cut.Find("form[data-confirm] input[type=hidden][name]").ShouldNotBeNull();
    }

    [Theory]
    [Trait("AC", "FEAT-014/S10")]
    [InlineData("verified", "notice-ok", "status")]
    [InlineData("already", "notice-ok", "status")]
    [InlineData("expired", "notice-error", "alert")]
    [InlineData("invalid", "notice-error", "alert")]
    [InlineData("no-longer-valid", "notice-error", "alert")]
    [InlineData("throttled", "notice-error", "alert")]
    public void ConfirmPage_Outcomes_UseTheNoticeClass_AndKeepTheirHooks(string result, string expectedClass, string role)
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo("/verify-email?result=" + result);
        var cut = Render<VerifyEmail>(p => p.AddCascadingValue(new DefaultHttpContext()));

        var message = cut.Find("p.notice#verification-message[data-outcome]");
        message.GetAttribute("data-outcome").ShouldBe(result);
        message.ClassList.ShouldContain(expectedClass);
        message.GetAttribute("role").ShouldBe(role);
    }
}
