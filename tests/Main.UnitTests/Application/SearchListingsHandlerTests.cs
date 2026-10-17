using System.Reflection;
using Main.Application.Listings.Search;
using Main.Application.Observability;
using Main.Application.Results;
using Main.Domain.Listings;
using Main.UnitTests.TestSupport;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace Main.UnitTests.Application;

public sealed class SearchListingsHandlerTests : IDisposable
{
    private readonly Mock<IListingSearch> _search = new(MockBehavior.Strict);
    private readonly TestMeterFactory _meters = new();

    public void Dispose() => _meters.Dispose();

    private SearchListingsHandler Handler() =>
        new(new SearchListingsValidator(), _search.Object, new MainMetrics(_meters), new FakeTimeProvider());

    private static ListingSummaryRow Row(double? metres = null, Guid? thumbnail = null) =>
        new(Guid.NewGuid(), "Lost cat - Antakalnis", ListingType.Lost, Species.Cat, "Vilnius, Antakalnis", new DateOnly(2026, 10, 14), false, thumbnail, metres, ListingBuilder.Now);

    [Fact]
    [Trait("AC", "FEAT-005/US-4/S1")]
    public async Task Handle_MapsTheRowsAndTheTotal_NoDistanceWithoutAnOrigin()
    {
        var thumbnail = Guid.NewGuid();
        _search.Setup(s => s.SearchAsync(It.IsAny<SearchListingsQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ListingSearchPage([Row(thumbnail: thumbnail), Row()], 30));

        var result = await Handler().HandleAsync(new SearchListingsQuery(), TestContext.Current.CancellationToken);

        var page = result.Value;
        (page.Page, page.PageSize, page.Total).ShouldBe((1, 20, 30));
        page.Items.Count.ShouldBe(2);
        page.Items[0].ThumbnailPhotoId.ShouldBe(thumbnail);
        page.Items.ShouldAllBe(item => item.ApproxDistanceKm == null);
        page.Items[0].Title.ShouldBe("Lost cat - Antakalnis");
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-4/S2")]
    [InlineData(2049.0, 2.0)]
    [InlineData(2050.0, 2.1)]
    [InlineData(2149.9, 2.1)]
    [InlineData(40.0, 0.0)]
    [InlineData(1000.0, 1.0)]
    [InlineData(0.0, 0.0)]
    public async Task Handle_DistanceIsKilometresRoundedToOneDecimal(double metres, double expected)
    {
        _search.Setup(s => s.SearchAsync(It.IsAny<SearchListingsQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ListingSearchPage([Row(metres)], 1));

        var result = await Handler().HandleAsync(new SearchListingsQuery(Latitude: 54.7, Longitude: 25.3, RadiusKm: 5, Sort: SearchSort.Distance), TestContext.Current.CancellationToken);

        result.Value.Items.Single().ApproxDistanceKm.ShouldBe(expected);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-4/S6")]
    public async Task Handle_InvalidQuery_IsInvalidAndNeverSearches()
    {
        var result = await Handler().HandleAsync(new SearchListingsQuery(PageSize: 500), TestContext.Current.CancellationToken);

        result.Status.ShouldBe(ResultStatus.Invalid);
        result.Errors["pageSize"].ShouldBe(["pageSize.out-of-range"]);
        _search.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-4/S5")]
    public async Task Handle_NoMatches_IsAnEmptyPage()
    {
        _search.Setup(s => s.SearchAsync(It.IsAny<SearchListingsQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ListingSearchPage([], 0));

        var result = await Handler().HandleAsync(new SearchListingsQuery(Text: "zebra"), TestContext.Current.CancellationToken);

        result.Value.Items.ShouldBeEmpty();
        result.Value.Total.ShouldBe(0);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-2/S7")]
    [Trait("AC", "FEAT-005/US-4/S8")]
    public void ListingSummary_HasNoDescriptionContactAuthorOrExactPointMember()
    {
        var names = typeof(ListingSummary).GetProperties(BindingFlags.Public | BindingFlags.Instance).Select(p => p.Name).ToList();

        names.ShouldBe(
            ["Id", "Title", "Type", "Species", "AreaText", "OccurredOn", "SightingOnly", "ThumbnailPhotoId", "ApproxDistanceKm", "CreatedAt"],
            ignoreOrder: true);
        names.ShouldNotContain(n => n.Contains("Description") || n.Contains("Phone") || n.Contains("Email") || n.Contains("Author")
            || n.Contains("Latitude") || n.Contains("Longitude") || n.Contains("Location") || n.Contains("Chip") || n.Contains("Contact"));
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-2/S7")]
    public void ListingSummaryRow_HasNoDescriptionContactAuthorOrExactPointMember()
    {
        var names = typeof(ListingSummaryRow).GetProperties(BindingFlags.Public | BindingFlags.Instance).Select(p => p.Name).ToList();

        names.ShouldNotContain(n => n.Contains("Description") || n.Contains("Phone") || n.Contains("Email") || n.Contains("Author")
            || n.Contains("Latitude") || n.Contains("Longitude") || n.Contains("Location") || n.Contains("Chip") || n.Contains("Contact"));
    }
}
