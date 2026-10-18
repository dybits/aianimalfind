using Main.Application.Abstractions;
using Main.Application.Listings;
using Main.Application.Listings.Details;
using Main.Application.Listings.Photos;
using Main.Application.Results;
using Main.Domain.Listings;
using Main.UnitTests.TestSupport;
using Moq;

namespace Main.UnitTests.Application;

/// <summary>The staff viewer on the public detail and photo endpoints (D7, plan P2; US-5/S5): the visibility matrix and the handlers.</summary>
public sealed class StaffViewerTests
{
    private static readonly Guid _staff = Guid.Parse("aaaaaaaa-0000-0000-0000-00000000000a");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static TheoryData<ListingStatus, bool, ListingVisibilityDecision> StaffListingMatrix => new()
    {
        { ListingStatus.Active, false, ListingVisibilityDecision.ShowStaff },
        { ListingStatus.Closed, false, ListingVisibilityDecision.ShowStaff },
        { ListingStatus.Removed, false, ListingVisibilityDecision.ShowStaff },
        { ListingStatus.Active, true, ListingVisibilityDecision.NotFound },
        { ListingStatus.Closed, true, ListingVisibilityDecision.NotFound },
        { ListingStatus.Removed, true, ListingVisibilityDecision.NotFound },
    };

    public static TheoryData<ListingStatus, bool, PhotoVisibilityDecision> StaffPhotoMatrix => new()
    {
        { ListingStatus.Active, false, PhotoVisibilityDecision.PublicCacheable },
        { ListingStatus.Closed, false, PhotoVisibilityDecision.PrivateNoStore },
        { ListingStatus.Removed, false, PhotoVisibilityDecision.PrivateNoStore },
        { ListingStatus.Active, true, PhotoVisibilityDecision.NotFound },
        { ListingStatus.Removed, true, PhotoVisibilityDecision.NotFound },
    };

    [Theory]
    [MemberData(nameof(StaffListingMatrix))]
    [Trait("AC", "FEAT-005/US-5/S5")]
    public void Staff_SeesEveryStatusOfAListingThatIsNotDeleted(ListingStatus status, bool isDeleted, ListingVisibilityDecision expected)
    {
        ListingVisibility.DecideListing(ViewerKind.Staff, status, isDeleted).ShouldBe(expected);
    }

    [Theory]
    [MemberData(nameof(StaffPhotoMatrix))]
    [Trait("AC", "FEAT-005/US-5/S5")]
    public void Staff_ReadsThePhotosOfClosedAndRemovedListingsButNeverFromACache(ListingStatus status, bool isDeleted, PhotoVisibilityDecision expected)
    {
        ListingVisibility.DecidePhoto(ViewerKind.Staff, status, isDeleted).ShouldBe(expected);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-5/S5")]
    public void ViewerOf_StaffIsTheLiveRoleCheckNotTheTokenAlone_AndTheAuthorStaysTheAuthor()
    {
        ListingVisibility.ViewerOf(_staff, ListingBuilder.AuthorId, isStaff: true).ShouldBe(ViewerKind.Staff);
        ListingVisibility.ViewerOf(_staff, ListingBuilder.AuthorId, isStaff: false).ShouldBe(ViewerKind.User);
        ListingVisibility.ViewerOf(_staff, ListingBuilder.AuthorId).ShouldBe(ViewerKind.User);
        ListingVisibility.ViewerOf(ListingBuilder.AuthorId, ListingBuilder.AuthorId, isStaff: true).ShouldBe(ViewerKind.Author);
        ListingVisibility.ViewerOf(null, ListingBuilder.AuthorId, isStaff: true).ShouldBe(ViewerKind.Anonymous);
    }

    // ---- detail handler ----

    private readonly Mock<IListingQueries> _queries = new(MockBehavior.Strict);
    private readonly Mock<IPhotoStore> _store = new(MockBehavior.Strict);

    private void SetupListing(PublicListingRow row, AuthorOnlyRow? authorOnly = null)
    {
        _queries.Setup(q => q.GetPublicAsync(ListingBuilder.ListingId, It.IsAny<CancellationToken>())).ReturnsAsync(row);
        _queries.Setup(q => q.GetAuthorOnlyAsync(ListingBuilder.ListingId, ListingBuilder.AuthorId, It.IsAny<CancellationToken>())).ReturnsAsync(authorOnly);
        _queries.Setup(q => q.GetAuthorEmailAsync(ListingBuilder.AuthorId, It.IsAny<CancellationToken>())).ReturnsAsync("author@example.com");
    }

    private Task<OperationResult<ListingDetailsView>> Get(bool isStaff, Guid? viewer = null) =>
        new GetListingHandler(_queries.Object).HandleAsync(ListingBuilder.ListingId, viewer ?? _staff, isStaff, Ct);

    [Theory]
    [InlineData(ListingStatus.Active)]
    [InlineData(ListingStatus.Closed)]
    [InlineData(ListingStatus.Removed)]
    [Trait("AC", "FEAT-005/US-5/S5")]
    public async Task GetListing_Staff_GetsTheStaffShapeInAnyStatusWithExactLocationChipRemovalAndAuthorEmail(ListingStatus status)
    {
        SetupListing(RowBuilder.Public(status), RowBuilder.AuthorOnly(removalReason: status == ListingStatus.Removed ? "Offensive content" : null));

        var view = (await Get(isStaff: true)).Value;

        view.IsStaff.ShouldBeTrue();
        view.IsAuthor.ShouldBeFalse();
        view.AuthorOnly.ShouldBeNull("the version and the contact settings are the author's alone");
        var staff = view.StaffOnly.ShouldNotBeNull();
        staff.ExactLatitude.ShouldBe(54.723412);
        staff.ChipNumber.ShouldBe("985112345678901");
        staff.AuthorEmail.ShouldBe("author@example.com");
        staff.RemovalReason.ShouldBe(status == ListingStatus.Removed ? "Offensive content" : null);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-5/S5")]
    public async Task GetListing_StaffOfADeletedListing_Is404()
    {
        _queries.Setup(q => q.GetPublicAsync(ListingBuilder.ListingId, It.IsAny<CancellationToken>())).ReturnsAsync(RowBuilder.Public(isDeleted: true));

        (await Get(isStaff: true)).Status.ShouldBe(ResultStatus.NotFound);
        _queries.Verify(q => q.GetAuthorEmailAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [InlineData(ListingStatus.Closed, ResultStatus.Gone)]
    [InlineData(ListingStatus.Removed, ResultStatus.NotFound)]
    [Trait("AC", "FEAT-005/US-5/S5")]
    public async Task GetListing_ARevokedModerator_IsTreatedAsAnyOtherUser_NoStaffShapeAndNoEmailRead(ListingStatus status, ResultStatus expected)
    {
        // The endpoint passes isStaff = false when Auth says the role is gone or cannot be asked (a public endpoint never answers 503).
        _queries.Setup(q => q.GetPublicAsync(ListingBuilder.ListingId, It.IsAny<CancellationToken>())).ReturnsAsync(RowBuilder.Public(status));

        (await Get(isStaff: false)).Status.ShouldBe(expected);
        _queries.Verify(q => q.GetAuthorEmailAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
        _queries.Verify(q => q.GetAuthorOnlyAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-5/S5")]
    public async Task GetListing_ARevokedModeratorOnAnActiveListing_GetsThePublicShape()
    {
        SetupListing(RowBuilder.Public());
        _queries.Invocations.Clear();

        var view = (await Get(isStaff: false)).Value;

        view.IsStaff.ShouldBeFalse();
        view.StaffOnly.ShouldBeNull();
        view.AuthorOnly.ShouldBeNull();
        _queries.Verify(q => q.GetAuthorEmailAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-5/S5")]
    public async Task GetListing_AStaffMemberWhoIsTheAuthor_GetsTheAuthorShape()
    {
        SetupListing(RowBuilder.Public(ListingStatus.Removed), RowBuilder.AuthorOnly(removalReason: "x"));

        var view = (await Get(isStaff: true, viewer: ListingBuilder.AuthorId)).Value;

        view.IsAuthor.ShouldBeTrue();
        view.AuthorOnly.ShouldNotBeNull();
        view.StaffOnly.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-5/S5")]
    public void StaffOnlyView_AndTheListing_PrintNothing()
    {
        var view = ListingViews.ForStaff(RowBuilder.Public(), RowBuilder.AuthorOnly(), "author@example.com");

        view.StaffOnly!.ToString().ShouldBe("[redacted]");
    }

    // ---- photo handler ----

    private static StoredPhoto Download() => new(new MemoryStream([1, 2, 3]), 3);

    private void SetupAccess(ListingStatus status, bool isDeleted = false) =>
        _queries.Setup(q => q.GetPhotoAccessAsync(ListingBuilder.ListingId, RowBuilder.Photo, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PhotoAccessRow(ListingBuilder.AuthorId, status, isDeleted));

    [Theory]
    [InlineData(ListingStatus.Closed)]
    [InlineData(ListingStatus.Removed)]
    [Trait("AC", "FEAT-005/US-5/S5")]
    public async Task GetPhoto_Staff_ReadsThePhotoOfAClosedOrRemovedListing_NeverCached(ListingStatus status)
    {
        SetupAccess(status);
        _store.Setup(s => s.OpenReadAsync(ListingBuilder.ListingId, RowBuilder.Photo, PhotoSize.Full, It.IsAny<CancellationToken>())).ReturnsAsync(Download());

        await using var content = (await new GetPhotoHandler(_queries.Object, _store.Object)
            .HandleAsync(ListingBuilder.ListingId, RowBuilder.Photo, PhotoSize.Full, _staff, isStaff: true, Ct)).Value;

        content.PublicCacheable.ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-5/S5")]
    public async Task GetPhoto_ARevokedModerator_GetsTheNotFoundOfAnyOtherUser_AndTheStoreIsNeverRead()
    {
        SetupAccess(ListingStatus.Removed);

        var result = await new GetPhotoHandler(_queries.Object, _store.Object)
            .HandleAsync(ListingBuilder.ListingId, RowBuilder.Photo, PhotoSize.Full, _staff, isStaff: false, Ct);

        result.Status.ShouldBe(ResultStatus.NotFound);
        _store.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-5/S5")]
    public async Task GetPhoto_StaffOfADeletedListing_Is404()
    {
        SetupAccess(ListingStatus.Active, isDeleted: true);

        var result = await new GetPhotoHandler(_queries.Object, _store.Object)
            .HandleAsync(ListingBuilder.ListingId, RowBuilder.Photo, PhotoSize.Full, _staff, isStaff: true, Ct);

        result.Status.ShouldBe(ResultStatus.NotFound);
        _store.VerifyNoOtherCalls();
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-5/S5")]
    [InlineData(ListingStatus.Active, false, 0)]
    [InlineData(ListingStatus.Closed, false, 1)]
    [InlineData(ListingStatus.Removed, false, 1)]
    [InlineData(ListingStatus.Removed, true, 0)]
    [InlineData(ListingStatus.Active, true, 0)]
    public async Task GetPhoto_TheStaffRoleIsAskedLazily_OnlyForAClosedOrRemovedListingOfSomeoneElse(ListingStatus status, bool viewerIsAuthor, int expectedAsks)
    {
        SetupAccess(status);
        _store.Setup(s => s.OpenReadAsync(ListingBuilder.ListingId, RowBuilder.Photo, PhotoSize.Full, It.IsAny<CancellationToken>())).ReturnsAsync(Download());
        var asks = 0;

        await using var content = (await new GetPhotoHandler(_queries.Object, _store.Object).HandleAsync(
            ListingBuilder.ListingId,
            RowBuilder.Photo,
            PhotoSize.Full,
            viewerIsAuthor ? ListingBuilder.AuthorId : _staff,
            _ =>
            {
                asks++;
                return Task.FromResult(true);
            },
            Ct)).Value;

        asks.ShouldBe(expectedAsks);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-5/S5")]
    public async Task GetPhoto_AnAnonymousVisitorOrADeletedListing_NeverAsksTheStaffRole()
    {
        SetupAccess(ListingStatus.Removed);
        var asks = 0;
        Task<bool> Ask(CancellationToken _)
        {
            asks++;
            return Task.FromResult(true);
        }

        (await new GetPhotoHandler(_queries.Object, _store.Object)
            .HandleAsync(ListingBuilder.ListingId, RowBuilder.Photo, PhotoSize.Full, viewerId: null, Ask, Ct)).Status.ShouldBe(ResultStatus.NotFound);

        asks.ShouldBe(0);
    }
}
