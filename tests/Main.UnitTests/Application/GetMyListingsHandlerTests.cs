using Main.Application.Abstractions;
using Main.Application.Listings.Mine;
using Main.Application.Results;
using Main.Domain.Listings;
using Main.UnitTests.TestSupport;
using Moq;

namespace Main.UnitTests.Application;

public sealed class GetMyListingsHandlerTests
{
    private readonly Mock<IListingQueries> _queries = new(MockBehavior.Strict);

    private GetMyListingsHandler Handler() => new(new GetMyListingsValidator(), _queries.Object);

    private static MyListingRow Row(ListingStatus status = ListingStatus.Active, CloseReason? reason = null, Guid? thumbnail = null) =>
        new(Guid.NewGuid(), "Found cat - Antakalnis", ListingType.Found, Species.Cat, status, "Vilnius, Antakalnis", new DateOnly(2026, 10, 14), reason, thumbnail, ListingBuilder.Now);

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S1")]
    public async Task Handle_ReturnsTheCallersRowsAndTheTotalAsGiven()
    {
        var thumbnail = Guid.NewGuid();
        _queries.Setup(q => q.GetMyListingsAsync(ListingBuilder.AuthorId, 1, 20, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new MyListingsPage([Row(thumbnail: thumbnail), Row(ListingStatus.Closed, CloseReason.Reunited)], 2));

        var result = await Handler().HandleAsync(new GetMyListingsQuery(ListingBuilder.AuthorId, 1, 20), TestContext.Current.CancellationToken);

        var view = result.Value;
        view.Total.ShouldBe(2);
        (view.Page, view.PageSize).ShouldBe((1, 20));
        view.Items.Select(item => item.Status).ShouldBe([ListingStatus.Active, ListingStatus.Closed]);
        view.Items[0].ThumbnailPhotoId.ShouldBe(thumbnail);
        view.Items[1].CloseReason.ShouldBe(CloseReason.Reunited);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-3/S9")]
    public async Task Handle_NoListings_IsAnEmptyPage()
    {
        _queries.Setup(q => q.GetMyListingsAsync(ListingBuilder.AuthorId, 1, 20, It.IsAny<CancellationToken>())).ReturnsAsync(new MyListingsPage([], 0));

        var view = (await Handler().HandleAsync(new GetMyListingsQuery(ListingBuilder.AuthorId, 1, 20), TestContext.Current.CancellationToken)).Value;

        view.Items.ShouldBeEmpty();
        view.Total.ShouldBe(0);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-3/S9")]
    public async Task Handle_AsksOnlyForTheCallersOwnListings()
    {
        var other = Guid.NewGuid();
        _queries.Setup(q => q.GetMyListingsAsync(other, 2, 5, It.IsAny<CancellationToken>())).ReturnsAsync(new MyListingsPage([], 0));

        await Handler().HandleAsync(new GetMyListingsQuery(other, 2, 5), TestContext.Current.CancellationToken);

        _queries.Verify(q => q.GetMyListingsAsync(It.Is<Guid>(id => id != other), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-3/S9")]
    [InlineData(1, 1, true)]
    [InlineData(1000, 50, true)]
    [InlineData(0, 20, false)]
    [InlineData(1001, 20, false)]
    [InlineData(1, 0, false)]
    [InlineData(1, 51, false)]
    [InlineData(-1, -1, false)]
    public async Task Handle_PageAndPageSizeBounds(int page, int pageSize, bool valid)
    {
        _queries.Setup(q => q.GetMyListingsAsync(ListingBuilder.AuthorId, page, pageSize, It.IsAny<CancellationToken>())).ReturnsAsync(new MyListingsPage([], 0));

        var result = await Handler().HandleAsync(new GetMyListingsQuery(ListingBuilder.AuthorId, page, pageSize), TestContext.Current.CancellationToken);

        (result.Status == ResultStatus.Ok).ShouldBe(valid);
        if (!valid)
        {
            result.Status.ShouldBe(ResultStatus.Invalid);
            result.Errors.Values.SelectMany(codes => codes).ShouldAllBe(code => code.EndsWith(".out-of-range", StringComparison.Ordinal));
            _queries.VerifyNoOtherCalls();
        }
    }

    [Fact]
    public async Task Handle_NullQuery_Throws()
    {
        await Should.ThrowAsync<ArgumentNullException>(() => Handler().HandleAsync(null!, TestContext.Current.CancellationToken));
    }
}
