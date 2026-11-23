using AIAnimalFind.Web.Auth;
using AIAnimalFind.Web.Components.Pages.Admin.Listings;
using AIAnimalFind.Web.Main;
using AIAnimalFind.Web.UnitTests.TestSupport;
using Bunit;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace AIAnimalFind.Web.UnitTests.Components;

/// <summary>An erased reporter or moderator has no email: the staff listing page shows "deleted user" for a null or empty one (FEAT-010 US-2).</summary>
public sealed class StaffDeletedUserTests : WebTestContext
{
    private static readonly Guid _listingId = Guid.Parse("5f0c2b7e-3a41-4d6f-9c1e-2b8a7d4e6f10");

    private readonly Mock<IMainApiClient> _main = new();
    private readonly Mock<IAuthenticationService> _authentication = new();
    private readonly DefaultHttpContext _http = new();

    public StaffDeletedUserTests()
    {
        Services.AddSingleton(_main.Object);
        Services.AddSingleton<RedirectManager>();
        Services.AddSingleton<MainResultNavigation>();
        MainClientDefaults.NoMatches(_main);
        MainClientDefaults.NoStaffMatches(_main);
        _http.RequestServices = new ServiceCollection().AddSingleton(_authentication.Object).BuildServiceProvider();
        _http.Request.ContentType = "application/x-www-form-urlencoded";
        _http.Request.Form = new FormCollection([]);
    }

    private IRenderedComponent<StaffListing> RenderWith(string? reporterEmail, string? actorEmail)
    {
        var staff = new StaffListingWire
        {
            Listing = new ListingDetailsWire
            {
                Id = _listingId,
                Title = "Found cat",
                Type = "Found",
                Species = "Cat",
                Status = "Active",
                AreaText = "Vilnius",
                ApproximateLocation = new ApproximateLocationWire(54.7233, 25.3327, 500),
                OccurredOn = new DateOnly(2026, 10, 14),
                Viewer = new ViewerWire(false, true),
                ExactLocation = new ExactLocationWire(54.723412, 25.332198, 500),
                AuthorEmail = "author@example.com",
            },
            Reports = [new StaffReportWire(Guid.NewGuid(), "SpamOrScam", "text", reporterEmail, new DateTimeOffset(2026, 10, 15, 8, 0, 0, TimeSpan.Zero), null, null)],
            Audit = [new AuditEntryWire("Removed", "Earlier reason", actorEmail, new DateTimeOffset(2026, 10, 15, 9, 0, 0, TimeSpan.Zero))],
        };
        _main.Setup(m => m.GetStaffListingAsync(_listingId, It.IsAny<CancellationToken>())).ReturnsAsync(MainResult<StaffListingWire>.Success(staff));
        Services.GetRequiredService<NavigationManager>().NavigateTo($"/admin/listings/{_listingId:D}");
        return Render<StaffListing>(p => p.Add(c => c.Id, _listingId).AddCascadingValue(_http));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [Trait("AC", "FEAT-010/US-2/S3")]
    public void Reporter_WithoutAnEmail_IsShownAsDeletedUser_AndTheReportStays(string? email)
    {
        var cut = RenderWith(email, "mod@example.com");

        cut.Find("[data-reporter]").TextContent.ShouldBe("Reported by deleted user");
        cut.Find("[data-reports] li").TextContent.ShouldContain("text");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [Trait("AC", "FEAT-010/US-2/S4")]
    public void Moderator_WithoutAnEmail_IsShownAsDeletedUser_AndTheReasonStays(string? email)
    {
        var cut = RenderWith("reporter@example.com", email);

        var entry = cut.Find("[data-audit] li");
        entry.TextContent.ShouldContain("UTC - deleted user");
        entry.TextContent.ShouldContain("Earlier reason");
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-2/S3")]
    public void LiveReporterAndModerator_StillShowTheirEmail()
    {
        var cut = RenderWith("reporter@example.com", "mod@example.com");

        cut.Find("[data-reporter]").TextContent.ShouldBe("Reported by reporter@example.com");
        cut.Find("[data-audit] li").TextContent.ShouldContain("mod@example.com");
        cut.Markup.ShouldNotContain("deleted user");
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-2/S3")]
    public void DeletedUserText_IsTheSameConstantEverywhere()
    {
        UiText.DeletedUser.ShouldBe("deleted user");
    }
}
