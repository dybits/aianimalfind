using AIAnimalFind.Web.Auth;
using AIAnimalFind.Web.Components.Account;
using AIAnimalFind.Web.Components.Layout;
using AIAnimalFind.Web.UnitTests.TestSupport;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace AIAnimalFind.Web.UnitTests.ColdStart;

/// <summary>The scripts and markup hooks of the cold-start notices (FEAT-019, ADR-0031): the shipped files are read, nothing runs in a browser.</summary>
public sealed class ColdStartScriptsAndMarkupTests : WebTestContext
{
    private static string Read(params string[] parts) => File.ReadAllText(Path.Combine([SourceTree.WebProject, .. parts]));

    [Fact]
    [Trait("AC", "FEAT-019/US-1/S1")]
    public void WakeScript_PollsTheStatusEndpoint_ReloadsOnReady_AndInjectsNoHtml()
    {
        var script = Read("wwwroot", "js", "wake.js");

        script.ShouldContain("/wake/status");
        script.ShouldContain("window.location.reload()");
        script.ShouldContain("data-wake-status");
        script.ShouldContain("data-wake-failed");
        script.ShouldNotContain("innerHTML");
        script.ShouldNotContain("localStorage");
        script.ShouldNotContain("sessionStorage");
        script.ShouldNotContain("document.cookie");
        script.ShouldNotContain("http-equiv");
    }

    [Fact]
    [Trait("AC", "FEAT-019/US-1/S3")]
    public void FormsScript_ShowsTheWakeNoticeAfterFiveSeconds_WithTextContentOnly()
    {
        var script = Read("wwwroot", "js", "forms.js");

        script.ShouldContain("data-wake-notice");
        script.ShouldContain("data-wake-after");
        script.ShouldContain(": 5) * 1000");
        script.ShouldContain("notice.textContent = notice.dataset.wakeText");
        script.ShouldNotContain("innerHTML");
    }

    [Fact]
    [Trait("AC", "FEAT-019/US-1/S3")]
    public void GoogleScript_ShowsTheNoticeAfterFiveSeconds_AndNeverCutsThePostShort()
    {
        var script = Read("wwwroot", "js", "google-signin.js");

        script.ShouldContain("wakeAfterMs = 5000");
        script.ShouldContain("show(wakeText)");
        script.ShouldNotContain("AbortController");
        script.ShouldNotContain("signal");
        script.ShouldNotContain("AbortSignal");
        script.ShouldNotContain("innerHTML");
    }

    [Fact]
    [Trait("AC", "FEAT-019/US-1")]
    public void App_LoadsTheWakeModule() =>
        Read("Components", "App.razor").ShouldContain("""<script type="module" src="/@Assets["js/wake.js"]"></script>""");

    [Theory]
    [InlineData("Components/Account/LoginForm.razor")]
    [InlineData("Components/Pages/Register.razor")]
    [InlineData("Components/Pages/Listings/NewListing.razor")]
    [Trait("AC", "FEAT-019/US-1/S3")]
    [Trait("AC", "FEAT-019/US-1/S4")]
    public void TheThreeSlowForms_IncludeTheWaitNotice_NextToTheirExistingHooks(string file)
    {
        var markup = Read(file.Split('/'));

        markup.ShouldContain("<WaitNotice />");
        markup.ShouldContain("data-submit-once");
    }

    [Fact]
    [Trait("AC", "FEAT-019/US-1/S4")]
    public void WaitNotice_IsAHiddenStatusRegion_WithTheSharedText()
    {
        var cut = Render<WaitNotice>();

        var notice = cut.Find("[data-wake-notice]");
        notice.GetAttribute("role").ShouldBe("status");
        notice.GetAttribute("aria-live").ShouldBe("polite");
        notice.HasAttribute("hidden").ShouldBeTrue();
        notice.GetAttribute("data-wake-text").ShouldBe(UiText.WakingText);
        notice.GetAttribute("data-wake-after").ShouldBe("5");
        notice.TextContent.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-019/US-1/S3")]
    public void LoginForm_HasOneWaitNotice_AndKeepsItsHooks()
    {
        Services.AddSingleton(new Mock<ISignInService>().Object);
        Services.AddSingleton<RedirectManager>();
        Services.GetRequiredService<NavigationManager>().NavigateTo("/login");

        var cut = Render<LoginForm>(p => p.AddCascadingValue(new Microsoft.AspNetCore.Http.DefaultHttpContext()));

        cut.FindAll("[data-wake-notice]").Count.ShouldBe(1);
        cut.Find("form[data-submit-once]").ShouldNotBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-019/US-1/S3")]
    public void GoogleButton_CarriesTheWakeText()
    {
        SetGoogle(enabled: true);
        Services.GetRequiredService<NavigationManager>().NavigateTo("/login");

        var cut = Render<GoogleSignInButton>();

        cut.Find("[data-google-signin]").GetAttribute("data-wake-text").ShouldBe(UiText.WakingText);
    }
}
