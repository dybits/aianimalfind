using Main.Application.Abstractions;
using Main.Application.Listings.Details;
using Main.Application.Results;
using Main.Domain.Listings;
using Main.UnitTests.TestSupport;
using Moq;

namespace Main.UnitTests.Application;

public sealed class GetListingHandlerTests
{
    private static readonly Guid _other = Guid.Parse("99999999-0000-0000-0000-000000000009");

    private readonly Mock<IListingQueries> _queries = new(MockBehavior.Strict);

    private GetListingHandler Handler() => new(_queries.Object);

    private void SetupPublic(PublicListingRow? row) =>
        _queries.Setup(q => q.GetPublicAsync(ListingBuilder.ListingId, It.IsAny<CancellationToken>())).ReturnsAsync(row);

    private Task<OperationResult<ListingDetailsView>> Get(Guid? viewer) =>
        Handler().HandleAsync(ListingBuilder.ListingId, viewer, TestContext.Current.CancellationToken);

    [Fact]
    [Trait("AC", "FEAT-005/US-5/S1")]
    public async Task Handle_VisitorOpensAnActiveListing_GetsThePublicShapeWithoutAnyAuthorOnlyValue()
    {
        SetupPublic(RowBuilder.Public());

        var result = await Get(viewer: null);

        result.Status.ShouldBe(ResultStatus.Ok);
        var view = result.Value;
        view.IsAuthor.ShouldBeFalse();
        view.AuthorOnly.ShouldBeNull();
        view.HasChip.ShouldBeTrue();
        view.ApproximateLatitude.ShouldBe(54.7233);
        view.Photos.ShouldHaveSingleItem().Id.ShouldBe(RowBuilder.Photo);
        _queries.Verify(q => q.GetAuthorOnlyAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-2/S7")]
    [Trait("AC", "FEAT-005/BR-4")]
    [Trait("AC", "FEAT-005/BR-6")]
    public async Task Handle_AnotherSignedInUser_GetsThePublicShapeNeverTheExactLocationOrChipNumber()
    {
        SetupPublic(RowBuilder.Public());

        var view = (await Get(_other)).Value;

        view.IsAuthor.ShouldBeFalse();
        view.AuthorOnly.ShouldBeNull();
        view.GetType().GetProperties().Select(p => p.Name).ShouldNotContain("AuthorId");
        view.GetType().GetProperties().Select(p => p.Name).ShouldNotContain("ChipNumber");
        _queries.Verify(q => q.GetAuthorOnlyAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S1")]
    [Trait("AC", "FEAT-005/US-5/S1")]
    public async Task Handle_TheAuthor_GetsTheAuthorShapeWithExactLocationChipNumberAndVersion()
    {
        SetupPublic(RowBuilder.Public());
        _queries.Setup(q => q.GetAuthorOnlyAsync(ListingBuilder.ListingId, ListingBuilder.AuthorId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(RowBuilder.AuthorOnly());

        var view = (await Get(ListingBuilder.AuthorId)).Value;

        view.IsAuthor.ShouldBeTrue();
        var author = view.AuthorOnly.ShouldNotBeNull();
        (author.ExactLatitude, author.ExactLongitude).ShouldBe((54.723412, 25.332187));
        author.ChipNumber.ShouldBe("985112345678901");
        author.Version.ShouldBe([0, 0, 0, 0, 0, 0, 7, 209]);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-5/S2")]
    public async Task Handle_ClosedListingOpenedByAVisitorOrAnotherUser_IsGoneWithNoDetails()
    {
        SetupPublic(RowBuilder.Public(ListingStatus.Closed));

        var visitor = await Get(null);
        var user = await Get(_other);

        visitor.Status.ShouldBe(ResultStatus.Gone);
        user.Status.ShouldBe(ResultStatus.Gone);
        visitor.Errors.ShouldBeEmpty();
        Should.Throw<InvalidOperationException>(() => visitor.Value);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-5/S2")]
    public async Task Handle_ClosedListingOpenedByItsAuthor_ShowsTheCloseReason()
    {
        SetupPublic(RowBuilder.Public(ListingStatus.Closed));
        _queries.Setup(q => q.GetAuthorOnlyAsync(ListingBuilder.ListingId, ListingBuilder.AuthorId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(RowBuilder.AuthorOnly(closeReason: CloseReason.Reunited));

        var view = (await Get(ListingBuilder.AuthorId)).Value;

        view.Status.ShouldBe(ListingStatus.Closed);
        view.AuthorOnly.ShouldNotBeNull().CloseReason.ShouldBe(CloseReason.Reunited);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-5/S3")]
    public async Task Handle_UnknownRemovedAndDeleted_AreOneAndTheSameNotFoundForANonAuthor()
    {
        SetupPublic(null);
        var unknown = await Get(_other);

        SetupPublic(RowBuilder.Public(ListingStatus.Removed));
        var removed = await Get(_other);

        SetupPublic(RowBuilder.Public(isDeleted: true));
        var deleted = await Get(_other);
        var deletedForAuthor = await Get(ListingBuilder.AuthorId);

        foreach (var result in new[] { unknown, removed, deleted, deletedForAuthor })
        {
            result.Status.ShouldBe(ResultStatus.NotFound);
            result.Code.ShouldBeNull();
            result.Errors.ShouldBeEmpty();
            result.RetryAfter.ShouldBeNull();
        }
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-3/S6")]
    public async Task Handle_RemovedListingOpenedByItsAuthor_ShowsTheReason()
    {
        SetupPublic(RowBuilder.Public(ListingStatus.Removed));
        _queries.Setup(q => q.GetAuthorOnlyAsync(ListingBuilder.ListingId, ListingBuilder.AuthorId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(RowBuilder.AuthorOnly(removalReason: "Offensive content"));

        var view = (await Get(ListingBuilder.AuthorId)).Value;

        view.Status.ShouldBe(ListingStatus.Removed);
        view.AuthorOnly.ShouldNotBeNull().RemovalReason.ShouldBe("Offensive content");
    }

    [Fact]
    public async Task Handle_AuthorRowDisappearsBetweenTheTwoReads_IsNotFound()
    {
        SetupPublic(RowBuilder.Public());
        _queries.Setup(q => q.GetAuthorOnlyAsync(ListingBuilder.ListingId, ListingBuilder.AuthorId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((AuthorOnlyRow?)null);

        (await Get(ListingBuilder.AuthorId)).Status.ShouldBe(ResultStatus.NotFound);
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-4/S8")]
    [InlineData(50, 300)]
    [InlineData(300, 300)]
    [InlineData(1000, 1000)]
    public async Task Handle_PublicRadius_IsNeverBelowTheGridSize(int radius, int shown)
    {
        SetupPublic(RowBuilder.Public(radiusMetres: radius));

        (await Get(null)).Value.ApproximateRadiusMetres.ShouldBe(shown);
    }

    [Fact]
    public void ForAuthor_FromTheAggregate_CarriesTheExactPointAndThePublicOne()
    {
        var listing = ListingBuilder.Created();

        var view = ListingViews.ForAuthor(listing);

        view.IsAuthor.ShouldBeTrue();
        view.ApproximateLatitude.ShouldBe(listing.PublicLocation.Latitude);
        view.AuthorOnly.ShouldNotBeNull().ExactLatitude.ShouldBe(listing.Location.Latitude);
        view.Photos.Count.ShouldBe(1);
    }
}
