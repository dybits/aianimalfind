using System.Security.Claims;
using Main.Api.Features.Listings;
using Main.Application.Abstractions;
using Main.Application.Listings.Details;
using Main.Application.Listings.Photos;
using Main.Domain.Listings;
using Main.UnitTests.TestSupport;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Moq;

namespace Main.UnitTests.Features;

/// <summary>
/// The staff viewer on the public detail and photo endpoints (D7, plan P2): the token role is only a pre-check, the answer comes from
/// Auth, and when Auth says no or cannot be asked the endpoint degrades to the public view - it never answers 503.
/// </summary>
public sealed class StaffReadEndpointsTests
{
    private static readonly Guid _moderator = Guid.Parse("aaaaaaaa-0000-0000-0000-00000000000a");

    private readonly Mock<IListingQueries> _queries = new(MockBehavior.Strict);
    private readonly Mock<IPhotoStore> _store = new(MockBehavior.Strict);
    private readonly Mock<ICurrentStaffRoleChecker> _staff = new(MockBehavior.Strict);

    private static ClaimsPrincipal Token(string roles)
    {
        var claims = new List<Claim> { new("sub", _moderator.ToString("D")), new("email", "moderator@example.com") };
        claims.AddRange(roles.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(role => new Claim("role", role)));
        return new ClaimsPrincipal(new ClaimsIdentity(claims, "test", "sub", "role"));
    }

    private void SetupAuth(StaffRoleCheck answer) =>
        _staff.Setup(s => s.CheckAsync(It.IsAny<CancellationToken>())).ReturnsAsync(answer);

    private void SetupListing(PublicListingRow row)
    {
        _queries.Setup(q => q.GetPublicAsync(ListingBuilder.ListingId, It.IsAny<CancellationToken>())).ReturnsAsync(row);
        _queries.Setup(q => q.GetAuthorOnlyAsync(ListingBuilder.ListingId, ListingBuilder.AuthorId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(RowBuilder.AuthorOnly(removalReason: row.Status == ListingStatus.Removed ? "Offensive content" : null));
        _queries.Setup(q => q.GetAuthorEmailAsync(ListingBuilder.AuthorId, It.IsAny<CancellationToken>())).ReturnsAsync("author@example.com");
    }

    private Task<IResult> GetListing(ClaimsPrincipal principal) =>
        GetListingEndpoint.HandleAsync(ListingBuilder.ListingId, principal, new GetListingHandler(_queries.Object), _staff.Object, TestContext.Current.CancellationToken);

    private async Task<(IResult Result, DefaultHttpContext Http)> GetPhoto(ClaimsPrincipal principal)
    {
        var http = new DefaultHttpContext();
        var result = await GetListingPhotoEndpoint.HandleAsync(
            ListingBuilder.ListingId, RowBuilder.Photo, principal, http, new GetPhotoHandler(_queries.Object, _store.Object), _staff.Object, TestContext.Current.CancellationToken);
        return (result, http);
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-5/S5")]
    [InlineData("Moderator")]
    [InlineData("Admin")]
    public async Task GetListing_AConfirmedModerator_SeesARemovedListingWithTheExactLocationTheRemovalAndTheAuthorEmail(string role)
    {
        SetupAuth(StaffRoleCheck.Staff);
        SetupListing(RowBuilder.Public(ListingStatus.Removed));

        var body = (await GetListing(Token(role))).ShouldBeOfType<Ok<ListingDetailsResponse>>().Value.ShouldNotBeNull();

        body.Status.ShouldBe(ListingStatus.Removed);
        body.Viewer.ShouldBe(new ViewerResponse(IsAuthor: false, IsStaff: true));
        body.ExactLocation.ShouldNotBeNull();
        body.ChipNumber.ShouldBe("985112345678901");
        body.Removal.ShouldNotBeNull().Reason.ShouldBe("Offensive content");
        body.AuthorEmail.ShouldBe("author@example.com");
        body.Version.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-5/S5")]
    public async Task GetListing_ARevokedModeratorWithAStillValidToken_GetsThePublicShapeOfAnActiveListing()
    {
        SetupAuth(StaffRoleCheck.NotStaff);
        SetupListing(RowBuilder.Public());

        var body = (await GetListing(Token("Moderator"))).ShouldBeOfType<Ok<ListingDetailsResponse>>().Value.ShouldNotBeNull();

        body.Viewer.IsStaff.ShouldBeFalse();
        body.ExactLocation.ShouldBeNull();
        body.ChipNumber.ShouldBeNull();
        body.AuthorEmail.ShouldBeNull();
        body.Removal.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-5/S5")]
    public async Task GetListing_ARevokedModerator_GetsTheNotFoundOfARemovedListing()
    {
        SetupAuth(StaffRoleCheck.NotStaff);
        SetupListing(RowBuilder.Public(ListingStatus.Removed));

        (await GetListing(Token("Moderator"))).ShouldBeOfType<ProblemHttpResult>().StatusCode.ShouldBe(404);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-5/S5")]
    public async Task GetListing_WhenAuthIsDown_ThePublicEndpointNeverAnswers503_ItShowsThePublicView()
    {
        SetupAuth(StaffRoleCheck.Unavailable);
        SetupListing(RowBuilder.Public());

        var active = (await GetListing(Token("Moderator"))).ShouldBeOfType<Ok<ListingDetailsResponse>>().Value.ShouldNotBeNull();
        active.Viewer.IsStaff.ShouldBeFalse();
        active.ExactLocation.ShouldBeNull();

        SetupListing(RowBuilder.Public(ListingStatus.Removed));
        (await GetListing(Token("Moderator"))).ShouldBeOfType<ProblemHttpResult>().StatusCode.ShouldBe(404);
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-5/S5")]
    [InlineData("")]
    [InlineData("User")]
    public async Task GetListing_AVisitorOrAPlainUser_NeverCostsAnAuthCall(string roles)
    {
        SetupListing(RowBuilder.Public());

        var principal = roles.Length == 0 ? new ClaimsPrincipal(new ClaimsIdentity()) : Token(roles);
        var body = (await GetListing(principal)).ShouldBeOfType<Ok<ListingDetailsResponse>>().Value.ShouldNotBeNull();

        body.Viewer.IsStaff.ShouldBeFalse();
        _staff.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-5/S5")]
    public async Task GetListing_AStaffMemberOfADeletedListing_Is404()
    {
        SetupAuth(StaffRoleCheck.Staff);
        _queries.Setup(q => q.GetPublicAsync(ListingBuilder.ListingId, It.IsAny<CancellationToken>())).ReturnsAsync(RowBuilder.Public(isDeleted: true));

        (await GetListing(Token("Admin"))).ShouldBeOfType<ProblemHttpResult>().StatusCode.ShouldBe(404);
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-1/S3")]
    public async Task GetListing_AStaffMemberOfAPurgedListing_Is404_NothingThrows()
    {
        SetupAuth(StaffRoleCheck.Staff);
        _queries.Setup(q => q.GetPublicAsync(ListingBuilder.ListingId, It.IsAny<CancellationToken>())).ReturnsAsync((PublicListingRow?)null);

        (await GetListing(Token("Admin"))).ShouldBeOfType<ProblemHttpResult>().StatusCode.ShouldBe(404);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-5/S5")]
    public async Task GetPhoto_AConfirmedModerator_ReadsAPhotoOfARemovedListing_NeverCached()
    {
        SetupAuth(StaffRoleCheck.Staff);
        _queries.Setup(q => q.GetPhotoAccessAsync(ListingBuilder.ListingId, RowBuilder.Photo, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PhotoAccessRow(ListingBuilder.AuthorId, ListingStatus.Removed, false));
        _store.Setup(s => s.OpenReadAsync(ListingBuilder.ListingId, RowBuilder.Photo, PhotoSize.Full, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new StoredPhoto(new MemoryStream([1, 2]), 2));

        var (result, http) = await GetPhoto(Token("Moderator"));

        result.ShouldBeOfType<FileStreamHttpResult>();
        http.Response.Headers.CacheControl.ToString().ShouldBe("private, no-store");
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-5/S5")]
    [InlineData(StaffRoleCheck.NotStaff)]
    [InlineData(StaffRoleCheck.Unavailable)]
    public async Task GetPhoto_ARevokedModeratorOrAnAuthOutage_IsTheNotFoundOfAnyoneElse(StaffRoleCheck answer)
    {
        SetupAuth(answer);
        _queries.Setup(q => q.GetPhotoAccessAsync(ListingBuilder.ListingId, RowBuilder.Photo, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PhotoAccessRow(ListingBuilder.AuthorId, ListingStatus.Removed, false));

        var (result, _) = await GetPhoto(Token("Moderator"));

        result.ShouldBeOfType<ProblemHttpResult>().StatusCode.ShouldBe(404);
        _store.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-5/S5")]
    public async Task GetPhoto_AnActiveListingPhotoForAModeratorToken_NeverAsksAuth()
    {
        // _staff is Strict and has no setup: any Auth call would throw.
        _queries.Setup(q => q.GetPhotoAccessAsync(ListingBuilder.ListingId, RowBuilder.Photo, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PhotoAccessRow(ListingBuilder.AuthorId, ListingStatus.Active, false));
        _store.Setup(s => s.OpenReadAsync(ListingBuilder.ListingId, RowBuilder.Photo, PhotoSize.Full, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new StoredPhoto(new MemoryStream([1, 2]), 2));

        var (result, http) = await GetPhoto(Token("Moderator"));

        result.ShouldBeOfType<FileStreamHttpResult>();
        http.Response.Headers.CacheControl.ToString().ShouldBe("private, max-age=300");
        _staff.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-5/S5")]
    public async Task GetPhoto_ARemovedListingPhotoForATokenWithoutAStaffRole_NeverAsksAuth()
    {
        _queries.Setup(q => q.GetPhotoAccessAsync(ListingBuilder.ListingId, RowBuilder.Photo, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PhotoAccessRow(ListingBuilder.AuthorId, ListingStatus.Removed, false));

        var (result, _) = await GetPhoto(Token("User"));

        result.ShouldBeOfType<ProblemHttpResult>().StatusCode.ShouldBe(404);
        _staff.VerifyNoOtherCalls();
    }
}
