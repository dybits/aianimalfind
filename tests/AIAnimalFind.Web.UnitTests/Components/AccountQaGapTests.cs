using System.Security.Claims;
using AIAnimalFind.Web.Auth;
using AIAnimalFind.Web.Main;
using AIAnimalFind.Web.UnitTests.TestSupport;
using Bunit;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using AccountPage = AIAnimalFind.Web.Components.Pages.Account;

namespace AIAnimalFind.Web.UnitTests.Components;

/// <summary>FEAT-038 QA: failure combinations, unverified edge cases and hostile text on the account page that the developer tests do not pin.</summary>
public sealed class AccountQaGapTests : WebTestContext
{
    private static readonly DateTimeOffset _now = new(2026, 12, 16, 12, 0, 0, TimeSpan.Zero);

    private readonly Mock<IMainApiClient> _main = new(MockBehavior.Strict);
    private readonly DefaultHttpContext _http = new();

    public AccountQaGapTests()
    {
        Services.AddSingleton(_main.Object);
        Services.AddSingleton<TimeProvider>(new Microsoft.Extensions.Time.Testing.FakeTimeProvider(_now));
        Listings(Listing());
        Requests();
        Prefs();
    }

    private static CancellationToken Any => It.IsAny<CancellationToken>();

    private static MyListingWire Listing(string status = "Active", string title = "Lost dog - Kaunas") => new()
    {
        Id = Guid.NewGuid(),
        Title = title,
        Status = status,
        OccurredOn = new DateOnly(2026, 12, 14),
        CreatedAt = _now,
    };

    private static MainResult<T> Fails<T>(MainUnavailableReason reason = MainUnavailableReason.ConnectionFailed) =>
        MainResult<T>.Failed(new MainFailure(null, null, MainFailure.NoFieldErrors, null, "00-abc", reason));

    private void Listings(params MyListingWire[] items) =>
        _main.Setup(m => m.GetMyListingsForAccountAsync(Any)).ReturnsAsync(MainResult<MyListingsWire>.Success(new MyListingsWire { Items = [.. items], Page = 1, PageSize = 50, Total = items.Length }));

    private void Requests(params ContactRequestItemWire[] items) =>
        _main.Setup(m => m.GetReceivedRequestsForAccountAsync(Any)).ReturnsAsync(MainResult<ContactRequestPageWire>.Success(new ContactRequestPageWire { Items = [.. items], Page = 1, PageSize = 20, Total = items.Length }));

    private void Prefs() =>
        _main.Setup(m => m.GetEmailPreferencesForAccountAsync(Any)).ReturnsAsync(MainResult<EmailPreferencesWire>.Success(new EmailPreferencesWire()));

    private IRenderedComponent<AccountPage> Render(ClaimsPrincipal? user = null) =>
        Render<AccountPage>(p => p.AddCascadingValue(State(user ?? VerifiedUser())).AddCascadingValue(_http));

    private static string[] Rows(IRenderedComponent<AccountPage> cut) => [.. cut.FindAll("[data-account-rows] > li[data-row]").Select(row => row.GetAttribute("data-row")!)];

    private static ContactRequestItemWire OpenRequest() => new() { Id = Guid.NewGuid(), Status = "Open", ExpiresAt = _now.AddDays(2) };

    [Fact]
    [Trait("AC", "FEAT-038/US-1")]
    public void RequestsWaking_Alone_KeepsTheContactSentence_NoWakingNotice_ListingsStay()
    {
        _main.Setup(m => m.GetReceivedRequestsForAccountAsync(Any)).ReturnsAsync(Fails<ContactRequestPageWire>(MainUnavailableReason.Waking));

        var cut = Render();

        cut.Find("[data-requests-unavailable]").TextContent.Trim().ShouldBe(ContactTexts.ContactUnavailable);
        cut.FindAll("[data-wake-status]").ShouldBeEmpty();
        cut.Find("[data-account-on-board]").TextContent.Trim().ShouldBe("1");
        cut.Find("[data-account-to-answer]").TextContent.ShouldNotContain("0", Case.Sensitive, "never a false zero");
    }

    [Fact]
    [Trait("AC", "FEAT-038/US-1")]
    public void ListingsFailing_AndRequestsWaking_ShowExactlyOneNotice()
    {
        _main.Setup(m => m.GetMyListingsForAccountAsync(Any)).ReturnsAsync(Fails<MyListingsWire>());
        _main.Setup(m => m.GetReceivedRequestsForAccountAsync(Any)).ReturnsAsync(Fails<ContactRequestPageWire>(MainUnavailableReason.Waking));

        var cut = Render();

        cut.FindAll("[data-listings-unavailable], [data-requests-unavailable], [data-wake-status]").Count.ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-038/US-1")]
    public void EverythingWaking_ShowsOneWakingNotice_NoZeroAnywhere_StatusStill200()
    {
        _main.Setup(m => m.GetMyListingsForAccountAsync(Any)).ReturnsAsync(Fails<MyListingsWire>(MainUnavailableReason.Waking));
        _main.Setup(m => m.GetReceivedRequestsForAccountAsync(Any)).ReturnsAsync(Fails<ContactRequestPageWire>(MainUnavailableReason.Waking));
        _main.Setup(m => m.GetEmailPreferencesForAccountAsync(Any)).ReturnsAsync(Fails<EmailPreferencesWire>(MainUnavailableReason.Waking));

        var cut = Render();

        cut.FindAll("[data-wake-status]").Count.ShouldBe(1);
        cut.FindAll("[data-requests-unavailable], [data-listings-unavailable]").ShouldBeEmpty();
        cut.Find("[data-account-on-board]").TextContent.ShouldNotMatch(@"\d");
        cut.Find("[data-account-to-answer]").TextContent.ShouldNotMatch(@"\d");
        cut.FindAll("[data-account-calm]").ShouldBeEmpty();
        _http.Response.StatusCode.ShouldBe(200);
    }

    [Theory]
    [InlineData("ConnectionFailed")]
    [InlineData("Waking")]
    [InlineData("Timeout")]
    [Trait("AC", "FEAT-038/US-2")]
    public void PreferencesFailing_Alone_HidesTheFormOnly(string reasonName)
    {
        var reason = Enum.Parse<MainUnavailableReason>(reasonName);
        Requests(OpenRequest());
        _main.Setup(m => m.GetEmailPreferencesForAccountAsync(Any)).ReturnsAsync(Fails<EmailPreferencesWire>(reason));

        var cut = Render();

        cut.FindAll("[data-settings-unavailable]").Count.ShouldBe(1);
        cut.FindAll("[data-listings-unavailable], [data-requests-unavailable], [data-wake-status]").ShouldBeEmpty();
        Rows(cut).ShouldBe(["requests"]);
        cut.Find("[data-account-to-answer]").TextContent.Trim().ShouldBe("1");
        cut.Find("a[data-delete-account]").GetAttribute("href").ShouldBe("/account/delete");
    }

    [Fact]
    [Trait("AC", "FEAT-038/US-1")]
    public void Unverified_WithNoListings_AndAnOpenRequest_SeesVerifyFirst_AndNoFalseCalmLine()
    {
        Listings();
        Requests(OpenRequest());

        var cut = Render(User());

        Rows(cut).First().ShouldBe("verify");
        Rows(cut).ShouldContain("requests");
        cut.FindAll("[data-account-calm]").ShouldBeEmpty();
        cut.Find("[data-account-on-board]").TextContent.Trim().ShouldBe("0");
    }

    [Fact]
    [Trait("AC", "FEAT-038/US-1")]
    public void Unverified_WithOnlyClosedListings_SeesVerifyFirst_AndNoActiveNotice_NoCalmLine()
    {
        Listings(Listing("Closed"), Listing("Removed"));

        var cut = Render(User());

        Rows(cut).First().ShouldBe("verify");
        cut.FindAll("[data-account-no-active]").Count.ShouldBe(1);
        cut.FindAll("[data-account-calm]").ShouldBeEmpty();
        cut.Find("h1").TextContent.Trim().ShouldBe("Welcome back");
    }

    [Fact]
    [Trait("AC", "FEAT-038/US-1")]
    public void HostileAndHugeAddress_IsEncoded_AndKeptWhole()
    {
        var email = "\"><img src=x onerror=alert(1)>" + new string('a', 200) + "@e.test";

        var cut = Render(VerifiedUser(email));

        cut.FindAll("img[onerror]").ShouldBeEmpty();
        cut.FindAll("script").ShouldBeEmpty();
        cut.Markup.ShouldContain("&lt;img src=x onerror=alert(1)&gt;");
        cut.Markup.ShouldContain(new string('a', 200));
    }

    [Fact]
    [Trait("AC", "FEAT-038/US-1")]
    public void UnicodeTitle_RendersAsWritten()
    {
        Listings(Listing(title: "Pamestas šuo – Vilnius 🐕 ‮txt"));

        Render().Markup.ShouldContain("Pamestas šuo – Vilnius 🐕");
    }
}
