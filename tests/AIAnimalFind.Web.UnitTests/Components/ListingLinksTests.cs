using AIAnimalFind.Web.Components.Layout;
using AIAnimalFind.Web.Components.Pages;
using AIAnimalFind.Web.UnitTests.TestSupport;
using Bunit;

namespace AIAnimalFind.Web.UnitTests.Components;

/// <summary>The ways into the listing pages: the header for signed-in people, the home page for everyone (a visitor is sent to sign in first).</summary>
public sealed class ListingLinksTests : WebTestContext
{
    [Fact]
    [Trait("AC", "FEAT-005/US-1/S1")]
    public void Header_SignedIn_LinksToTheFormAndToMyListings()
    {
        var cut = Render<SiteHeader>(p => p.AddCascadingValue(State(User())));

        var links = cut.FindAll("a").ToDictionary(a => a.TextContent, a => a.GetAttribute("href"));
        links["New listing"].ShouldBe("/listings/new");
        links["My listings"].ShouldBe("/my/listings");
    }

    [Fact]
    public void Header_Anonymous_HasNoListingLinks()
    {
        var cut = Render<SiteHeader>(p => p.AddCascadingValue(State(Anonymous())));

        cut.FindAll("a").Select(a => a.GetAttribute("href")).ShouldNotContain("/listings/new");
        cut.FindAll("a").Select(a => a.GetAttribute("href")).ShouldNotContain("/my/listings");
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-1/S1")]
    [InlineData(false)]
    [InlineData(true)]
    public void Home_OffersBothWaysToPost_ToEveryone(bool signedIn)
    {
        var cut = Render<Home>(p => p.AddCascadingValue(State(signedIn ? User() : Anonymous())));

        cut.Find("a[href='/listings/new?type=lost']").TextContent.ShouldBe("I lost a pet");
        cut.Find("a[href='/listings/new?type=found']").TextContent.ShouldBe("I found a pet");
    }
}
