using System.Net;
using System.Security.Claims;
using System.Text.RegularExpressions;
using AIAnimalFind.Web.Auth;
using AIAnimalFind.Web.Main;
using AIAnimalFind.Web.UnitTests.TestSupport;
using Bunit;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Testing;
using Moq;
using AccountPage = AIAnimalFind.Web.Components.Pages.Account;
using StopPage = AIAnimalFind.Web.Components.Pages.MatchEmailsStop;

namespace AIAnimalFind.Web.UnitTests.Components;

/// <summary>The AI-match e-mail switch on the account page, the stop page of the e-mail link and the BFF post (FEAT-025 T7).</summary>
public sealed class MatchEmailsWebTests : WebTestContext
{
    private readonly Mock<IMainApiClient> _main = new();
    private readonly Mock<IAuthenticationService> _authentication = new();
    private readonly Mock<IAntiforgery> _antiforgery = new();
    private readonly DefaultHttpContext _http = new();

    public MatchEmailsWebTests()
    {
        Services.AddSingleton(_main.Object);
        Services.AddSingleton<RedirectManager>();
        Services.AddSingleton<MainResultNavigation>();
        _main.Setup(m => m.GetMyListingsForAccountAsync(It.IsAny<CancellationToken>())).ReturnsAsync(MainResult<MyListingsWire>.Success(new MyListingsWire { Items = [] }));
        _main.Setup(m => m.GetReceivedRequestsForAccountAsync(It.IsAny<CancellationToken>())).ReturnsAsync(MainResult<ContactRequestPageWire>.Success(new ContactRequestPageWire { Items = [] }));
        _http.RequestServices = new ServiceCollection().AddSingleton(_authentication.Object).BuildServiceProvider();
        _http.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", "3f2c1a5e-7a0b-4c53-9f38-5f6c7a1d2b10"), new Claim("sid", "sid-1"), new Claim(SessionCookie.EmailClaim, "anna.k@example.com")], SessionCookie.Scheme));
    }

    private static CancellationToken Any => It.IsAny<CancellationToken>();

    private static MainResult<EmailPreferencesWire> Preferences(bool ai) =>
        MainResult<EmailPreferencesWire>.Success(new EmailPreferencesWire { AiMatchEmails = ai, ChipMatchEmailsAlwaysOn = true });

    private static MainResult<EmailPreferencesWire> Fails(int? status = null, MainUnavailableReason? reason = null) =>
        MainResult<EmailPreferencesWire>.Failed(new MainFailure(status, null, MainFailure.NoFieldErrors, null, "00-abc", reason));

    private void GetReturns(MainResult<EmailPreferencesWire> result)
    {
        _main.Setup(m => m.GetEmailPreferencesAsync(Any)).ReturnsAsync(result);
        _main.Setup(m => m.GetEmailPreferencesForAccountAsync(Any)).ReturnsAsync(result);
    }

    private void SetReturns(MainResult<EmailPreferencesWire> result) => _main.Setup(m => m.SetEmailPreferencesAsync(It.IsAny<bool>(), Any)).ReturnsAsync(result);

    private IRenderedComponent<AccountPage> RenderAccount(string query = "")
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo($"/account{query}");
        return Render<AccountPage>(p => p.AddCascadingValue(State(User("anna.k@example.com"))).AddCascadingValue(_http));
    }

    private IRenderedComponent<StopPage> RenderStop(bool post = false)
    {
        _http.Request.Method = post ? "POST" : "GET";
        Services.GetRequiredService<NavigationManager>().NavigateTo(MatchEmailTexts.StopPath);
        return Render<StopPage>(p => p.AddCascadingValue(_http));
    }

    // ---- the account page ----

    [Theory]
    [Trait("AC", "FEAT-025/US-3")]
    [InlineData(true)]
    [InlineData(false)]
    public void Account_SwitchIsCheckedOrNot_AsMainSays(bool on)
    {
        GetReturns(Preferences(on));

        var cut = RenderAccount();

        var box = cut.Find("input#ai-match-emails");
        box.HasAttribute("checked").ShouldBe(on);
        box.GetAttribute("type").ShouldBe("checkbox");
        box.GetAttribute("name").ShouldBe("aiMatchEmails");
    }

    [Fact]
    [Trait("AC", "FEAT-025/US-3")]
    public void Account_SwitchIsAccessible_LabelledAndDescribed_AndPostsWithAntiforgery()
    {
        GetReturns(Preferences(true));

        var cut = RenderAccount();

        cut.Find("label[for=ai-match-emails]").TextContent.ShouldBe(MatchEmailTexts.AiLabel);
        var describedBy = cut.Find("input#ai-match-emails").GetAttribute("aria-describedby")!;
        cut.Find($"#{describedBy}").TextContent.ShouldContain("cannot be switched off while your listing is active");
        var form = cut.Find("section[data-match-emails] form");
        form.GetAttribute("method").ShouldBe("post");
        form.GetAttribute("action").ShouldBe("/account/match-emails");
        form.InnerHtml.ShouldContain(FakeAntiforgeryStateProvider.TokenValue);
    }

    [Fact]
    [Trait("AC", "FEAT-025/US-3")]
    public void Account_MainDown_SaysTheSettingsAreNotAvailable_AndTheRestOfThePageWorks()
    {
        GetReturns(Fails(reason: MainUnavailableReason.ConnectionFailed));

        var cut = RenderAccount();

        cut.Find("[data-settings-unavailable]").TextContent.ShouldBe("Settings are not available right now.");
        cut.FindAll("section[data-match-emails] form").ShouldBeEmpty();
        cut.Find("h1").TextContent.ShouldStartWith("Welcome");
        cut.Find("a[data-delete-account]").ShouldNotBeNull();
        cut.FindAll("[data-listings-unavailable], [data-requests-unavailable]").ShouldBeEmpty();
        cut.FindAll(".ac-tag a").Count.ShouldBe(4);
    }

    [Theory]
    [Trait("AC", "FEAT-025/US-3")]
    [InlineData("?saved=match-emails", "Your e-mail settings were saved.", false)]
    [InlineData("?saved=match-emails-failed", "Your settings could not be saved. Try again later.", true)]
    public void Account_SavedNotice_IsAStatusFromAFixedList(string query, string text, bool error)
    {
        GetReturns(Preferences(true));

        var notice = RenderAccount(query).Find("[data-saved]");

        notice.TextContent.ShouldBe(text);
        notice.GetAttribute("role").ShouldBe("status");
        notice.ClassList.Contains("notice-error").ShouldBe(error);
    }

    [Fact]
    [Trait("AC", "FEAT-025/US-3")]
    public void Account_AnUnknownSavedValue_ShowsNoNotice_SoACraftedLinkClaimsNothing()
    {
        GetReturns(Preferences(true));

        RenderAccount("?saved=<script>alert(1)</script>").FindAll("[data-saved]").ShouldBeEmpty();
    }

    // ---- the stop page ----

    [Fact]
    [Trait("AC", "FEAT-025/US-4")]
    public void StopPage_Get_ShowsTheConfirmation_AndNeverChangesAnything()
    {
        GetReturns(Preferences(true));
        SetReturns(Preferences(false));

        var cut = RenderStop();

        cut.Find("h1").TextContent.ShouldBe("Stop AI-match e-mails?");
        cut.Find("button[data-stop]").TextContent.ShouldBe("Stop AI-match e-mails");
        cut.Find("form").GetAttribute("method").ShouldBe("post");
        _main.Verify(m => m.SetEmailPreferencesAsync(It.IsAny<bool>(), Any), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-025/US-4")]
    public void StopPage_AlreadyOff_SaysSo_WithALinkToTheAccount_AndNoForm()
    {
        GetReturns(Preferences(false));

        var cut = RenderStop();

        cut.Find("h1").TextContent.ShouldBe("AI-match e-mails are already off");
        cut.Find("a[data-account]").GetAttribute("href").ShouldBe("/account");
        cut.FindAll("form").ShouldBeEmpty();
        _main.Verify(m => m.SetEmailPreferencesAsync(It.IsAny<bool>(), Any), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-025/US-4")]
    public async Task StopPage_Post_SwitchesOffOnce_AndShowsTheResult()
    {
        SetReturns(Preferences(false));

        var cut = RenderStop(post: true);
        await cut.Find("form[method=post]").SubmitAsync();

        _main.Verify(m => m.SetEmailPreferencesAsync(false, Any), Times.Once);
        _main.Verify(m => m.GetEmailPreferencesAsync(Any), Times.Never);
        cut.Find("[data-stopped]").TextContent.ShouldBe("You will no longer get AI-match e-mails. Turn them back on in your account.");
        cut.Find("a[data-account]").GetAttribute("href").ShouldBe("/account");
    }

    [Fact]
    [Trait("AC", "FEAT-025/US-4")]
    public async Task StopPage_PostWhileMainIsDown_SaysItFailed_AndStatus503()
    {
        SetReturns(Fails(reason: MainUnavailableReason.Timeout));

        var cut = RenderStop(post: true);
        await cut.Find("form[method=post]").SubmitAsync();

        cut.Find("[data-unavailable]").TextContent.ShouldBe(MatchEmailTexts.StopFailed);
        _http.Response.StatusCode.ShouldBe(503);
    }

    [Fact]
    [Trait("AC", "FEAT-025/US-4")]
    public void StopPage_GetWhileMainIsDown_SaysItIsUnavailable_AndChangesNothing()
    {
        GetReturns(Fails(reason: MainUnavailableReason.ServerError));

        var cut = RenderStop();

        cut.Find("[data-unavailable]").ShouldNotBeNull();
        _http.Response.StatusCode.ShouldBe(503);
        _main.Verify(m => m.SetEmailPreferencesAsync(It.IsAny<bool>(), Any), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-025/US-4")]
    public void StopPage_ASessionThatEnded_GoesToTheLoginAndBackHere()
    {
        GetReturns(Fails(status: 401));

        RenderStop();

        var uri = Services.GetRequiredService<NavigationManager>().Uri;
        uri.ShouldContain("/login?returnUrl=");
        Uri.UnescapeDataString(uri).ShouldContain("returnUrl=/account/match-emails/stop");
    }

    [Fact]
    [Trait("AC", "FEAT-025/US-4")]
    public void StopPage_TheLinkCarriesNoQueryNoTokenAndNoPersonalData()
    {
        MatchEmailTexts.StopPath.ShouldBe("/account/match-emails/stop");
        MatchEmailTexts.StopPath.ShouldNotContain("?");
        ReturnUrlPolicy.Resolve(MatchEmailTexts.StopPath).ShouldBe(MatchEmailTexts.StopPath);
        File.ReadAllText(Path.Combine(SourceTree.WebProject, "Components", "Pages", "MatchEmailsStop.razor")).ShouldContain("FormName=\"match-emails-stop\"");
    }

    // ---- the BFF post ----

    private async Task<(int Status, string Location)> PostAsync(string? checkbox, bool validToken = true)
    {
        _http.Request.Method = "POST";
        _http.Request.ContentType = "application/x-www-form-urlencoded";
        _http.Request.Body = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(checkbox is null ? string.Empty : $"aiMatchEmails={checkbox}"));
        if (validToken)
        {
            _antiforgery.Setup(a => a.ValidateRequestAsync(_http)).Returns(Task.CompletedTask);
        }
        else
        {
            _antiforgery.Setup(a => a.ValidateRequestAsync(_http)).ThrowsAsync(new AntiforgeryValidationException("bad token"));
        }

        var result = await MatchEmailEndpoints.HandleAsync(_http, _antiforgery.Object, _main.Object);
        _http.Response.Body = new MemoryStream();
        await result.ExecuteAsync(_http);
        return (_http.Response.StatusCode, _http.Response.Headers.Location.ToString());
    }

    [Fact]
    [Trait("AC", "FEAT-025/US-3")]
    public async Task Post_InvalidAntiforgery_Is400_AndMainIsNeverCalled()
    {
        var (status, location) = await PostAsync("true", validToken: false);

        status.ShouldBe(400);
        location.ShouldBeEmpty();
        _main.Verify(m => m.SetEmailPreferencesAsync(It.IsAny<bool>(), Any), Times.Never);
    }

    [Theory]
    [Trait("AC", "FEAT-025/US-3")]
    [InlineData("true", true)]
    [InlineData(null, false)]
    [InlineData("false", false)]
    [InlineData("yes", false)]
    public async Task Post_TickedMeansOn_AbsentOrAnythingElseMeansOff(string? field, bool expected)
    {
        SetReturns(Preferences(expected));

        var (status, location) = await PostAsync(field);

        status.ShouldBe(303);
        location.ShouldBe("/account?saved=match-emails");
        _main.Verify(m => m.SetEmailPreferencesAsync(expected, Any), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-025/US-3")]
    public async Task Post_MainFails_RedirectsWithTheFailedNotice_NeverMainsText()
    {
        SetReturns(Fails(reason: MainUnavailableReason.ConnectionFailed));

        var (status, location) = await PostAsync("true");

        status.ShouldBe(303);
        location.ShouldBe("/account?saved=match-emails-failed");
    }

    [Fact]
    [Trait("AC", "FEAT-025/US-3")]
    public async Task Post_SessionEnded_SignsOut_AndGoesToTheLoginWithAReturnToTheAccount()
    {
        SetReturns(Fails(status: 401));

        var (status, location) = await PostAsync("true");

        status.ShouldBe(303);
        location.ShouldStartWith("/login?returnUrl=");
        _authentication.Verify(a => a.SignOutAsync(It.IsAny<HttpContext>(), SessionCookie.Scheme, It.IsAny<AuthenticationProperties>()), Times.Once);
    }

    // ---- the Main client ----

    [Fact]
    [Trait("AC", "FEAT-025/US-3")]
    public async Task Client_GetAndPut_UseTheRouteWithTheBearerAndSendOnlyTheChoice()
    {
        var tokens = new Mock<ISessionAccessToken>();
        tokens.Setup(t => t.GetAsync(Any)).ReturnsAsync("AT-secret");
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.OK, """{"aiMatchEmails":false,"chipMatchEmailsAlwaysOn":true}""");
        var options = new MainApiOptions { BaseUrl = "https://main.test/", Timeout = TimeSpan.FromSeconds(10), UploadTimeout = TimeSpan.FromSeconds(90) };
        var http = new HttpClient(handler);
        MainApiClient.Configure(http, options);
        var client = new MainApiClient(http, Microsoft.Extensions.Options.Options.Create(options), tokens.Object, new FakeLogger<MainApiClient>());

        var read = await client.GetEmailPreferencesAsync(Xunit.TestContext.Current.CancellationToken);
        var write = await client.SetEmailPreferencesAsync(false, Xunit.TestContext.Current.CancellationToken);

        read.Value.AiMatchEmails.ShouldBeFalse();
        write.IsSuccess.ShouldBeTrue();
        handler.Requests.Count.ShouldBe(2);
        handler.Requests[0].Method.ShouldBe(HttpMethod.Get);
        handler.Requests[0].Uri.ShouldBe(new Uri("https://main.test/api/my/email-preferences"));
        handler.Requests[1].Method.ShouldBe(HttpMethod.Put);
        handler.Requests[1].Authorization.ShouldBe("Bearer AT-secret");
        Regex.Replace(handler.Requests[1].Body!, @"\s", string.Empty).ShouldBe("""{"aiMatchEmails":false}""");
    }
}
