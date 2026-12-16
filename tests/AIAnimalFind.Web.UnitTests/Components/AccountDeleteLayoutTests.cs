using AIAnimalFind.Web.Auth;
using AIAnimalFind.Web.Auth.Account;
using AIAnimalFind.Web.Components.Layout;
using AIAnimalFind.Web.Main;
using AIAnimalFind.Web.UnitTests.TestSupport;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using DeletePage = AIAnimalFind.Web.Components.Pages.AccountDelete;

namespace AIAnimalFind.Web.UnitTests.Components;

/// <summary>FEAT-038 T3: the delete page in the style of the account page. The behaviour tests stay in <see cref="AccountDeletePageTests"/>; these pin the markup.</summary>
public sealed class AccountDeleteLayoutTests : WebTestContext
{
    private readonly Mock<IAuthAccountClient> _account = new();
    private readonly DefaultHttpContext _http = new();

    public AccountDeleteLayoutTests()
    {
        Services.AddSingleton(_account.Object);
        Services.AddSingleton<RedirectManager>();
        Services.AddSingleton<MainResultNavigation>();
        _http.User = User("anna.k@example.com");
        _http.Request.ContentType = "application/x-www-form-urlencoded";
        _http.Request.Form = new FormCollection([]);
        Info(AccountResult<DeletionInfoWire>.Success(new DeletionInfoWire("Password", null)));
    }

    private static CancellationToken Any => It.IsAny<CancellationToken>();

    private void Info(AccountResult<DeletionInfoWire> result) => _account.Setup(a => a.GetDeletionInfoAsync(Any)).ReturnsAsync(result);

    private IRenderedComponent<DeletePage> RenderPage(bool post = false)
    {
        _http.Request.Method = post ? "POST" : "GET";
        Services.GetRequiredService<NavigationManager>().NavigateTo("/account/delete");
        return Render<DeletePage>(p => p.AddCascadingValue(_http));
    }

    [Fact]
    [Trait("AC", "FEAT-038/US-3")]
    public void ThePage_UsesTheBleedLayout_WhoseBannerStaysOnThisPage()
    {
        var layout = typeof(DeletePage).GetCustomAttributes(typeof(LayoutAttribute), inherit: false).Cast<LayoutAttribute>().Single();

        layout.LayoutType.ShouldBe(typeof(BleedLayout));
        File.ReadAllText(Path.Combine(SourceTree.WebProject, "Components", "Layout", "BleedLayout.razor")).ShouldContain("<UnverifiedBanner />");
    }

    [Fact]
    [Trait("AC", "FEAT-038/US-3")]
    public void Form_State_HasTheBackLink_OneH1_OneSheet_AndTheTwoListsInside()
    {
        var cut = RenderPage();

        cut.Find("a.cr-back").GetAttribute("href").ShouldBe("/account");
        cut.Find("a.cr-back").TextContent.ShouldBe("Back to your account");
        cut.FindAll("h1").Count.ShouldBe(1);
        cut.Find("h1").ClassList.ShouldContain("page-title");
        var sheet = cut.Find("section.note.tape.ac-delete");
        cut.FindAll("section.ac-delete").Count.ShouldBe(1);
        sheet.QuerySelectorAll(".ac-cols .deletion-lists").Length.ShouldBe(2);
        sheet.QuerySelector("form[method=post]").ShouldNotBeNull();
        sheet.QuerySelector("[data-warning]").ShouldNotBeNull();
        cut.FindAll("[data-warning] svg").ShouldBeEmpty("the notice draws its own icon");
        cut.FindAll("[data-deleted] li svg, [data-kept] li svg").ShouldAllBe(icon => icon.GetAttribute("aria-hidden") == "true");
        cut.FindAll("[data-deleted] li svg").Count.ShouldBe(5);
        cut.FindAll("[data-kept] li svg").Count.ShouldBe(4);
        cut.Find("a[data-cancel]").GetAttribute("href").ShouldBe("/account");
        cut.Markup.ShouldNotContain("style=");
    }

    [Fact]
    [Trait("AC", "FEAT-038/US-3")]
    public void BlockedState_IsOneSheet_WithNoForm()
    {
        Info(AccountResult<DeletionInfoWire>.Success(new DeletionInfoWire("Password", "LastAdmin")));

        var cut = RenderPage();

        cut.FindAll("section.ac-delete").Count.ShouldBe(1);
        cut.Find("section.ac-delete [data-last-admin]").ShouldNotBeNull();
        cut.Find("section.ac-delete [data-last-admin-link]").GetAttribute("href").ShouldBe("/admin/users");
        cut.FindAll("form").ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-038/US-3")]
    public void UnavailableState_IsOneSheet_WithTheNoticeAndTheCancelLink()
    {
        Info(AccountResult<DeletionInfoWire>.Failed(new AccountFailure(503, null, null, null, null)));

        var cut = RenderPage();

        cut.FindAll("section.ac-delete").Count.ShouldBe(1);
        cut.Find("section.ac-delete [data-unavailable]").ShouldNotBeNull();
        cut.Find("section.ac-delete [data-cancel]").GetAttribute("href").ShouldBe("/account");
        cut.FindAll("form").ShouldBeEmpty();
    }

    [Theory]
    [Trait("AC", "FEAT-038/US-3")]
    [InlineData(true)]
    [InlineData(false)]
    public void ThePendingForm_OnAPost_IsLastInTheFile_AndOutsideTheSheet(bool blocked)
    {
        Info(blocked
            ? AccountResult<DeletionInfoWire>.Success(new DeletionInfoWire("Password", "LastAdmin"))
            : AccountResult<DeletionInfoWire>.Failed(new AccountFailure(503, null, null, null, null)));

        var cut = RenderPage(post: true);

        var forms = cut.FindAll("form");
        forms.Count.ShouldBe(1, "never both forms at once");
        forms[0].Closest("section.ac-delete").ShouldBeNull();
        cut.Find("section.ac-delete").QuerySelector("form").ShouldBeNull();

        var source = File.ReadAllText(Path.Combine(SourceTree.WebProject, "Components", "Pages", "AccountDelete.razor"));
        source.IndexOf("</section>", StringComparison.Ordinal).ShouldBeLessThan(source.IndexOf("@if (_formPending)", StringComparison.Ordinal));
        source.LastIndexOf("<EditForm", StringComparison.Ordinal).ShouldBeGreaterThan(source.IndexOf("@if (_formPending)", StringComparison.Ordinal));
        source.IndexOf("@code", StringComparison.Ordinal).ShouldBeGreaterThan(source.LastIndexOf("<EditForm", StringComparison.Ordinal));
    }

    [Fact]
    [Trait("AC", "FEAT-038/US-3")]
    public void ThePassword_IsNeverEchoedInTheMarkup()
    {
        var cut = RenderPage();

        cut.Find("input#password").HasAttribute("value").ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-038/US-3")]
    public void TheLoadMessage_IsEncoded_NotMarkup()
    {
        Info(AccountResult<DeletionInfoWire>.Failed(new AccountFailure(503, null, null, null, null)));

        var cut = RenderPage();

        cut.FindAll("section.ac-delete img, section.ac-delete script").ShouldBeEmpty();
    }
}
