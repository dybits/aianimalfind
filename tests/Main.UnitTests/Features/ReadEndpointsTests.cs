using System.Security.Claims;
using Main.Api.Features.Listings;
using Main.Api.Features.MyListings;
using Main.Api.Hosting;
using Main.Application.Abstractions;
using Main.Application.Listings.Details;
using Main.Application.Listings.Mine;
using Main.Application.Listings.Photos;
using Main.Domain.Listings;
using Main.UnitTests.TestSupport;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Moq;

namespace Main.UnitTests.Features;

/// <summary>The read endpoints called as methods: viewer from the token, result to status, and the headers of a served photo.</summary>
public sealed class ReadEndpointsTests
{
    private static readonly Guid _other = Guid.Parse("99999999-0000-0000-0000-000000000009");

    private readonly Mock<IListingQueries> _queries = new(MockBehavior.Strict);
    private readonly Mock<IPhotoStore> _store = new(MockBehavior.Strict);

    // Strict: a visitor, a user and an author never reach Auth (the token pre-check), so any call fails the test.
    private readonly Mock<ICurrentStaffRoleChecker> _staff = new(MockBehavior.Strict);

    private static ClaimsPrincipal Anonymous => new(new ClaimsIdentity());

    private void SetupListing(PublicListingRow? row, AuthorOnlyRow? authorOnly = null)
    {
        _queries.Setup(q => q.GetPublicAsync(ListingBuilder.ListingId, It.IsAny<CancellationToken>())).ReturnsAsync(row);
        _queries.Setup(q => q.GetAuthorOnlyAsync(ListingBuilder.ListingId, ListingBuilder.AuthorId, It.IsAny<CancellationToken>())).ReturnsAsync(authorOnly);
    }

    private Task<IResult> GetListing(ClaimsPrincipal principal) =>
        GetListingEndpoint.HandleAsync(ListingBuilder.ListingId, principal, new GetListingHandler(_queries.Object), _staff.Object, TestContext.Current.CancellationToken);

    [Fact]
    [Trait("AC", "FEAT-005/US-5/S1")]
    public async Task GetListing_Visitor_GetsThePublicShapeWithoutAuthorOnlyMembers()
    {
        SetupListing(RowBuilder.Public());

        var result = await GetListing(Anonymous);

        var body = result.ShouldBeOfType<Ok<ListingDetailsResponse>>().Value.ShouldNotBeNull();
        body.Viewer.ShouldBe(new ViewerResponse(IsAuthor: false, IsStaff: false));
        body.ExactLocation.ShouldBeNull();
        body.ChipNumber.ShouldBeNull();
        body.Version.ShouldBeNull();
        body.HasChip.ShouldBeTrue();
        body.ApproximateLocation.ShouldBe(new ApproximateLocationResponse(54.7233, 25.3327, 500));
        body.Photos.ShouldHaveSingleItem().Id.ShouldBe(RowBuilder.Photo);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-5/S1")]
    public async Task GetListing_TheAuthor_GetsTheExactLocationChipNumberAndVersionAsBase64()
    {
        SetupListing(RowBuilder.Public(), RowBuilder.AuthorOnly());

        var body = (await GetListing(MultipartRequest.Principal())).ShouldBeOfType<Ok<ListingDetailsResponse>>().Value.ShouldNotBeNull();

        body.Viewer.IsAuthor.ShouldBeTrue();
        body.ExactLocation.ShouldBe(new ExactLocationResponse(54.723412, 25.332187, 0));
        body.ChipNumber.ShouldBe("985112345678901");
        body.Version.ShouldBe(Convert.ToBase64String([0, 0, 0, 0, 0, 0, 7, 209]));
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-5/S1")]
    public async Task GetListing_AnotherSignedInUser_GetsThePublicShape()
    {
        SetupListing(RowBuilder.Public());

        var body = (await GetListing(MultipartRequest.Principal(_other))).ShouldBeOfType<Ok<ListingDetailsResponse>>().Value.ShouldNotBeNull();

        body.Viewer.IsAuthor.ShouldBeFalse();
        body.ExactLocation.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-5/S2")]
    public async Task GetListing_Closed_IsA410ForAVisitor()
    {
        SetupListing(RowBuilder.Public(ListingStatus.Closed));

        var problem = (await GetListing(Anonymous)).ShouldBeOfType<ProblemHttpResult>();

        problem.StatusCode.ShouldBe(410);
        problem.ProblemDetails.Type.ShouldBe("https://aianimalfind.dev/problems/listing-closed");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-5/S3")]
    public async Task GetListing_UnknownRemovedAndDeleted_AreThreeIdenticalNotFoundBodies()
    {
        SetupListing(null);
        var unknown = (await GetListing(Anonymous)).ShouldBeOfType<ProblemHttpResult>();
        SetupListing(RowBuilder.Public(ListingStatus.Removed));
        var removed = (await GetListing(MultipartRequest.Principal(_other))).ShouldBeOfType<ProblemHttpResult>();
        SetupListing(RowBuilder.Public(isDeleted: true));
        var deleted = (await GetListing(MultipartRequest.Principal())).ShouldBeOfType<ProblemHttpResult>();

        foreach (var problem in new[] { unknown, removed, deleted })
        {
            problem.StatusCode.ShouldBe(404);
            problem.ProblemDetails.Detail.ShouldBeNull();
            problem.ProblemDetails.Type.ShouldBe(unknown.ProblemDetails.Type);
            problem.ProblemDetails.Title.ShouldBe(unknown.ProblemDetails.Title);
        }
    }

    private async Task<(IResult Result, DefaultHttpContext Http)> GetPhoto(ClaimsPrincipal principal, string? size = null)
    {
        var http = new DefaultHttpContext();
        var result = await GetListingPhotoEndpoint.HandleAsync(
            ListingBuilder.ListingId,
            RowBuilder.Photo,
            principal,
            http,
            new GetPhotoHandler(_queries.Object, _store.Object),
            _staff.Object,
            TestContext.Current.CancellationToken,
            size);
        return (result, http);
    }

    private void SetupPhoto(ListingStatus status, byte[]? bytes, PhotoSize size = PhotoSize.Full)
    {
        _queries.Setup(q => q.GetPhotoAccessAsync(ListingBuilder.ListingId, RowBuilder.Photo, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PhotoAccessRow(ListingBuilder.AuthorId, status, false));
        _store.Setup(s => s.OpenReadAsync(ListingBuilder.ListingId, RowBuilder.Photo, size, It.IsAny<CancellationToken>()))
            .ReturnsAsync(bytes is null ? null : new StoredPhoto(new MemoryStream(bytes), bytes.Length));
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-5/S4")]
    [Trait("AC", "FEAT-005/BR-7")]
    public async Task GetPhoto_ActivePhoto_IsStreamedAsJpegWithTheHardenedHeaders()
    {
        SetupPhoto(ListingStatus.Active, [1, 2, 3, 4, 5], PhotoSize.Thumb);

        var (result, http) = await GetPhoto(Anonymous, "thumb");

        var stream = result.ShouldBeOfType<FileStreamHttpResult>();
        stream.ContentType.ShouldBe("image/jpeg");
        http.Response.Headers.CacheControl.ToString().ShouldBe("private, max-age=300");
        http.Response.Headers.ContentDisposition.ToString().ShouldBe("inline");
        http.Response.Headers.ContentSecurityPolicy.ToString().ShouldBe("default-src 'none'");
        http.Response.ContentLength.ShouldBe(5);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-5/S4")]
    public async Task GetPhoto_TheAuthorsPhotoOfAClosedListing_IsNeverCached()
    {
        SetupPhoto(ListingStatus.Closed, [1, 2]);

        var (result, http) = await GetPhoto(MultipartRequest.Principal());

        result.ShouldBeOfType<FileStreamHttpResult>();
        http.Response.Headers.CacheControl.ToString().ShouldBe("private, no-store");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-5/S4")]
    public async Task GetPhoto_ClosedListingForThePublic_IsNotFound()
    {
        SetupPhoto(ListingStatus.Closed, [1, 2]);

        var (result, _) = await GetPhoto(Anonymous);

        result.ShouldBeOfType<ProblemHttpResult>().StatusCode.ShouldBe(404);
        _store.Verify(s => s.OpenReadAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<PhotoSize>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-5/S4")]
    [InlineData(null, PhotoSize.Full)]
    [InlineData("", PhotoSize.Full)]
    [InlineData("full", PhotoSize.Full)]
    [InlineData("FULL", PhotoSize.Full)]
    [InlineData("thumb", PhotoSize.Thumb)]
    [InlineData("Thumb", PhotoSize.Thumb)]
    public void TryParseSize_AcceptsAbsentThumbAndFull(string? value, PhotoSize expected)
    {
        GetListingPhotoEndpoint.TryParseSize(value, out var size).ShouldBeTrue();
        size.ShouldBe(expected);
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-5/S4")]
    [InlineData("original")]
    [InlineData("1024")]
    [InlineData("thumb ")]
    [InlineData("../full")]
    public async Task GetPhoto_AnyOtherSize_Is400WithACodeAndNoEcho(string size)
    {
        var (result, _) = await GetPhoto(Anonymous, size);

        var problem = result.ShouldBeOfType<ValidationProblem>();
        problem.ProblemDetails.Errors["size"].ShouldBe(["size.invalid"]);
        _queries.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-5/S4")]
    public async Task GetPhoto_StoreDown_Is503()
    {
        _queries.Setup(q => q.GetPhotoAccessAsync(ListingBuilder.ListingId, RowBuilder.Photo, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PhotoAccessRow(ListingBuilder.AuthorId, ListingStatus.Active, false));
        _store.Setup(s => s.OpenReadAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<PhotoSize>(), It.IsAny<CancellationToken>())).ThrowsAsync(new PhotoStoreUnavailableException());

        var (result, _) = await GetPhoto(Anonymous);

        result.ShouldBeOfType<ProblemWithRetryAfter>().Problem.StatusCode.ShouldBe(503);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-5/S4")]
    public async Task GetPhoto_TheStoredStream_IsReleasedWhenTheResponseEnds()
    {
        var stream = new MemoryStream([1, 2, 3]);
        _queries.Setup(q => q.GetPhotoAccessAsync(ListingBuilder.ListingId, RowBuilder.Photo, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PhotoAccessRow(ListingBuilder.AuthorId, ListingStatus.Active, false));
        _store.Setup(s => s.OpenReadAsync(ListingBuilder.ListingId, RowBuilder.Photo, PhotoSize.Full, It.IsAny<CancellationToken>())).ReturnsAsync(new StoredPhoto(stream, 3));
        var features = new Microsoft.AspNetCore.Http.Features.FeatureCollection();
        var responseFeature = new CompletionCapturingResponseFeature();
        features.Set<Microsoft.AspNetCore.Http.Features.IHttpResponseFeature>(responseFeature);
        var http = new DefaultHttpContext(features);

        await GetListingPhotoEndpoint.HandleAsync(
            ListingBuilder.ListingId, RowBuilder.Photo, Anonymous, http, new GetPhotoHandler(_queries.Object, _store.Object), _staff.Object, TestContext.Current.CancellationToken);
        stream.CanRead.ShouldBeTrue();
        foreach (var (callback, state) in responseFeature.Completed)
        {
            await callback(state);
        }

        stream.CanRead.ShouldBeFalse();
    }

    private sealed class CompletionCapturingResponseFeature : Microsoft.AspNetCore.Http.Features.HttpResponseFeature
    {
        public List<(Func<object, Task> Callback, object State)> Completed { get; } = [];

        public override void OnCompleted(Func<object, Task> callback, object state) => Completed.Add((callback, state));
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-3/S9")]
    public async Task MyListings_Anonymous_Is401()
    {
        var result = await MyListingsEndpoints.HandleAsync(Anonymous, new GetMyListingsHandler(new GetMyListingsValidator(), _queries.Object), TestContext.Current.CancellationToken);

        result.ShouldBeOfType<ProblemHttpResult>().StatusCode.ShouldBe(401);
        _queries.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-3/S9")]
    public async Task MyListings_AsksForTheTokenUsersListingsWithTheDefaultPaging()
    {
        _queries.Setup(q => q.GetMyListingsAsync(ListingBuilder.AuthorId, 1, 20, It.IsAny<CancellationToken>())).ReturnsAsync(new MyListingsPage([], 0));

        var result = await MyListingsEndpoints.HandleAsync(MultipartRequest.Principal(), new GetMyListingsHandler(new GetMyListingsValidator(), _queries.Object), TestContext.Current.CancellationToken);

        var body = result.ShouldBeOfType<Ok<MyListingsPageResponse>>().Value.ShouldNotBeNull();
        (body.Page, body.PageSize, body.Total).ShouldBe((1, 20, 0));
        body.Items.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-3/S9")]
    public async Task MyListings_MapsRowsAndOmitsAbsentOptionalMembers()
    {
        _queries.Setup(q => q.GetMyListingsAsync(ListingBuilder.AuthorId, 2, 5, It.IsAny<CancellationToken>())).ReturnsAsync(new MyListingsPage(
            [new MyListingRow(ListingBuilder.ListingId, "Lost dog - Kaunas", ListingType.Lost, Species.Dog, ListingStatus.Closed, "Kaunas", new DateOnly(2026, 10, 1), CloseReason.Reunited, null, ListingBuilder.Now)],
            11));

        var result = await MyListingsEndpoints.HandleAsync(
            MultipartRequest.Principal(), new GetMyListingsHandler(new GetMyListingsValidator(), _queries.Object), TestContext.Current.CancellationToken, page: 2, pageSize: 5);

        var body = result.ShouldBeOfType<Ok<MyListingsPageResponse>>().Value.ShouldNotBeNull();
        body.Total.ShouldBe(11);
        var item = body.Items.ShouldHaveSingleItem();
        (item.Status, item.CloseReason, item.ThumbnailPhotoId).ShouldBe((ListingStatus.Closed, CloseReason.Reunited, null));
        System.Text.Json.JsonSerializer.Serialize(item, JsonForTests.Options).ShouldNotContain("thumbnailPhotoId");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-3/S9")]
    public async Task MyListings_PageSizeAboveFifty_IsAValidationProblem()
    {
        var result = await MyListingsEndpoints.HandleAsync(
            MultipartRequest.Principal(), new GetMyListingsHandler(new GetMyListingsValidator(), _queries.Object), TestContext.Current.CancellationToken, pageSize: 500);

        result.ShouldBeOfType<ValidationProblem>().ProblemDetails.Errors["pageSize"].ShouldBe(["pageSize.out-of-range"]);
    }
}
