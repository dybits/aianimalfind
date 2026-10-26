using System.Security.Claims;
using Main.Api.Features.Listings;
using Main.Api.Hosting;
using Main.Application.Abstractions;
using Main.Application.Listings;
using Main.Application.Photos;
using Main.UnitTests.TestSupport;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Options;
using Moq;

namespace Main.UnitTests.Features;

/// <summary>The create endpoint called as a method with real multipart requests: form to command, result to status and problem.</summary>
public sealed class CreateListingEndpointTests : IDisposable
{
    private readonly CreateListingFixture _fixture = new();

    public void Dispose() => _fixture.Dispose();

    private Task<IResult> CallAsync(DefaultHttpContext context, ClaimsPrincipal? principal = null, ListingsOptions? options = null) =>
        CreateListingEndpoint.HandleAsync(
            context.Request,
            principal ?? MultipartRequest.Principal(),
            _fixture.Handler(),
            Options.Create(options ?? _fixture.Options),
            TestContext.Current.CancellationToken);

    private async Task<IResult> PostAsync(Action<Dictionary<string, string>>? change = null, int photos = 2, ClaimsPrincipal? principal = null)
    {
        var fields = MultipartRequest.ValidFields();
        change?.Invoke(fields);
        return await CallAsync(await MultipartRequest.BuildAsync(fields, photos), principal);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S1")]
    public async Task Post_AValidFoundListing_Is201WithTheLocationAndTheAuthorView()
    {
        _fixture.WithQuota().WithIds(2).WithProcessedPhotos().WithUploads().WithTransaction();

        var result = await PostAsync();

        var created = result.ShouldBeOfType<Created<ListingDetailsResponse>>();
        created.Location.ShouldBe($"/api/listings/{CreateListingFixture.ListingId}");
        var body = created.Value.ShouldNotBeNull();
        body.Title.ShouldBe("Found cat - Antakalnis");
        body.Viewer.IsAuthor.ShouldBeTrue();
        body.ExactLocation.ShouldBe(new ExactLocationResponse(54.7234, 25.3321, 500));
        body.Photos.Count.ShouldBe(2);
        body.Version.ShouldNotBeNull();
        _fixture.Added.ShouldHaveSingleItem().AuthorId.ShouldBe(ListingBuilder.AuthorId);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S1")]
    public async Task Post_TheAuthorAndEmailComeFromTheTokenNeverFromTheForm()
    {
        _fixture.WithQuota().WithIds(1).WithProcessedPhotos().WithUploads().WithTransaction();
        var other = Guid.Parse("99999999-0000-0000-0000-000000000009");

        await PostAsync(fields =>
        {
            fields["authorId"] = other.ToString();
            fields["userId"] = other.ToString();
            fields["email"] = "attacker@example.com";
        }, photos: 1);

        _fixture.Added.Single().AuthorId.ShouldBe(ListingBuilder.AuthorId);
        _fixture.Authors.Verify(a => a.UpsertAsync(ListingBuilder.AuthorId, "anna@example.com", It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S2")]
    public async Task Post_LostWithoutPhotos_Is201()
    {
        _fixture.WithQuota().WithIds(0).WithTransaction();

        var result = await PostAsync(fields => { fields["type"] = "Lost"; fields.Remove("whereNow"); }, photos: 0);

        result.ShouldBeOfType<Created<ListingDetailsResponse>>().Value!.Photos.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S8")]
    [Trait("AC", "FEAT-005/US-8/S4")]
    public async Task Post_WithoutAUser_Is401AndNothingIsRead()
    {
        var result = await PostAsync(principal: new ClaimsPrincipal(new ClaimsIdentity()));

        result.ShouldBeOfType<ProblemHttpResult>().StatusCode.ShouldBe(401);
        _fixture.Quota.VerifyNoOtherCalls();
        _fixture.Images.VerifyNoOtherCalls();
        _fixture.UnitOfWork.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-8/S4")]
    public async Task Post_ATokenWithoutAnEmailClaim_Is401BecauseTheAuthorSnapshotNeedsIt()
    {
        var result = await PostAsync(principal: MultipartRequest.Principal(email: null));

        result.ShouldBeOfType<ProblemHttpResult>().StatusCode.ShouldBe(401);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-8/S3")]
    public async Task Post_ABodyThatIsNotMultipart_Is415()
    {
        var context = new DefaultHttpContext();
        context.Request.ContentType = "application/json";

        var result = await CallAsync(context);

        result.ShouldBeOfType<ProblemHttpResult>().StatusCode.ShouldBe(415);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S5")]
    public async Task Post_UnparsableOrMissingFields_Are400WithCodesAndNothingElseHappens()
    {
        var result = await PostAsync(fields =>
        {
            fields["occurredOn"] = "yesterday";
            fields.Remove("type");
        });

        var problem = result.ShouldBeOfType<ValidationProblem>();
        problem.ProblemDetails.Errors["occurredOn"].ShouldBe(["occurredOn.invalid"]);
        problem.ProblemDetails.Errors["type"].ShouldBe(["type.required"]);
        _fixture.Quota.VerifyNoOtherCalls();
        _fixture.Images.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S3")]
    public async Task Post_FoundWithoutPhotos_IsAValidationProblem()
    {
        var result = await PostAsync(photos: 0);

        result.ShouldBeOfType<ValidationProblem>().ProblemDetails.Errors["photos"].ShouldBe(["photos.found-needs-one"]);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S4")]
    public async Task Post_ARejectedPhoto_IsAValidationProblemKeyedByItsIndex()
    {
        _fixture.WithQuota();
        _fixture.Images.Setup(i => i.ProcessAsync(It.IsAny<Stream>(), It.IsAny<CancellationToken>())).ReturnsAsync(new RejectedImage(PhotoErrorCodes.UnsupportedType));

        var result = await PostAsync(photos: 1);

        result.ShouldBeOfType<ValidationProblem>().ProblemDetails.Errors["photos[0]"].ShouldBe([PhotoErrorCodes.UnsupportedType]);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S7")]
    public async Task Post_DailyLimit_Is429WithRetryAfterAndTheStableType()
    {
        _fixture.WithQuota(createdInWindow: 5, oldest: ListingBuilder.Now.AddHours(-20));

        var result = await PostAsync();

        var problem = result.ShouldBeOfType<ProblemWithRetryAfter>();
        problem.Problem.StatusCode.ShouldBe(429);
        problem.Problem.ProblemDetails.Type.ShouldBe("https://aianimalfind.dev/problems/daily-listing-limit");
        problem.RetryAfterSeconds.ShouldBe(4 * 3600);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-8/S1")]
    public async Task Post_ActiveLimit_Is409WithTheStableType()
    {
        _fixture.WithQuota(active: 20);

        var result = await PostAsync();

        var problem = result.ShouldBeOfType<ProblemHttpResult>();
        problem.StatusCode.ShouldBe(409);
        problem.ProblemDetails.Type.ShouldBe("https://aianimalfind.dev/problems/active-listing-limit");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S1")]
    public async Task Post_PhotoStoreDown_Is503WithRetryAfter()
    {
        _fixture.WithQuota().WithIds(1).WithProcessedPhotos().WithDeletes();
        _fixture.Store.Setup(s => s.UploadAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<PhotoSize>(), It.IsAny<ReadOnlyMemory<byte>>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new PhotoStoreUnavailableException());

        var result = await PostAsync(photos: 1);

        var problem = result.ShouldBeOfType<ProblemWithRetryAfter>();
        problem.Problem.StatusCode.ShouldBe(503);
        problem.Problem.ProblemDetails.Type.ShouldBe("https://aianimalfind.dev/problems/photo-store-unavailable");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-8/S3")]
    public async Task Post_MoreFormValuesThanTheLimit_Is400Unreadable()
    {
        var fields = MultipartRequest.ValidFields();
        for (var index = 0; index < CreateListingEndpoint.MaxFormValues + 1; index++)
        {
            fields[$"extra{index}"] = "x";
        }

        var result = await CallAsync(await MultipartRequest.BuildAsync(fields, photos: 0));

        var problem = result.ShouldBeOfType<ProblemHttpResult>();
        problem.StatusCode.ShouldBe(400);
        problem.ProblemDetails.Detail.ShouldBe("The request could not be read.");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-8/S3")]
    public async Task Post_ABodyOverTheConfiguredRequestLimit_Is400UnreadableWithoutBeingProcessed()
    {
        var context = await MultipartRequest.BuildAsync(MultipartRequest.ValidFields(), photos: 2, fileBytes: 4000);

        var result = await CallAsync(context, options: new ListingsOptions { MaxRequestBytes = 2000 });

        result.ShouldBeOfType<ProblemHttpResult>().StatusCode.ShouldBe(400);
        _fixture.Quota.VerifyNoOtherCalls();
        _fixture.Images.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Post_NullRequest_Throws()
    {
        await Should.ThrowAsync<ArgumentNullException>(() => CreateListingEndpoint.HandleAsync(
            null!, MultipartRequest.Principal(), _fixture.Handler(), Options.Create(_fixture.Options), TestContext.Current.CancellationToken));
    }
}
