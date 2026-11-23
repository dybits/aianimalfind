using System.Security.Claims;
using Main.Api.Features.Listings;
using Main.Api.Hosting;
using Main.Application.Abstractions;
using Main.Application.Listings.Close;
using Main.Application.Listings.Delete;
using Main.Application.Listings.Reopen;
using Main.Application.Results;
using Main.Domain;
using Main.Domain.Listings;
using Main.UnitTests.TestSupport;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using Moq;

namespace Main.UnitTests.Features;

/// <summary>The edit, close, reopen, and delete endpoints called as methods: token to command, result to status and problem.</summary>
public sealed class ManageEndpointsTests : IDisposable
{
    private static readonly ClaimsPrincipal _nobody = new(new ClaimsIdentity());
    private static readonly System.Text.Json.JsonSerializerOptions _web = new(System.Text.Json.JsonSerializerDefaults.Web);
    private static readonly Guid _new1 = Guid.Parse("eeeeeeee-0000-0000-0000-000000000001");

    private readonly ManageListingFixture _fixture = new();

    public void Dispose() => _fixture.Dispose();

    private static Dictionary<string, string> EditFields() => new()
    {
        ["version"] = Convert.ToBase64String(ManageListingFixture.Version),
        ["occurredOn"] = "2026-10-14",
        ["areaText"] = "Vilnius, Zverynas",
        ["latitude"] = "54.7234",
        ["longitude"] = "25.3321",
        ["radiusMetres"] = "600",
        ["description"] = "Updated text",
        ["whereNow"] = "WithFinder",
    };

    private Task<IResult> Put(DefaultHttpContext context, ClaimsPrincipal? principal = null, Guid? id = null) =>
        EditListingEndpoint.HandleAsync(
            id ?? ListingBuilder.ListingId,
            context.Request,
            principal ?? MultipartRequest.Principal(),
            _fixture.EditHandler(),
            Options.Create(_fixture.Options),
            TestContext.Current.CancellationToken);

    // ---- edit ----

    [Fact]
    [Trait("AC", "FEAT-005/US-3/S1")]
    public async Task Put_ValidForm_Is200WithTheAuthorViewAndANewVersionField()
    {
        var stored = ManageListingFixture.StoredListing(photos: 2);
        _fixture.WithRow(stored).WithTransaction(stored).WithChecksPassing().WithDeletes().WithNewIds(_new1);
        var context = await MultipartRequest.BuildAsync(EditFields(), photos: 1, repeated: [new("removePhotoIds", stored.Photos[0].Id.ToString())]);

        var result = await Put(context);

        var body = result.ShouldBeOfType<Ok<ListingDetailsResponse>>().Value.ShouldNotBeNull();
        body.Description.ShouldBe("Updated text");
        body.Photos.Count.ShouldBe(2);
        body.Version.ShouldNotBeNull();
        _fixture.OutboxRows.ShouldBe([ListingBuilder.ListingId]);
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-5/S3")]
    public async Task Put_OldContactFields_AreIgnored_AndTheResponseCarriesNoContactMember()
    {
        var stored = ManageListingFixture.StoredListing(photos: 1);
        _fixture.WithRow(stored).WithTransaction(stored);
        var fields = EditFields();
        fields["showEmail"] = "true";
        fields["showPhone"] = "on";
        fields["phone"] = "not a phone at all";

        var result = await Put(await MultipartRequest.BuildAsync(fields));

        var body = result.ShouldBeOfType<Ok<ListingDetailsResponse>>().Value.ShouldNotBeNull();
        var json = System.Text.Json.JsonSerializer.Serialize(body, _web);
        json.Replace("\"contactable\":true", string.Empty, StringComparison.Ordinal).ShouldNotContain("contact", Case.Insensitive);
        json.ShouldNotContain("phone", Case.Insensitive);
        json.ShouldNotContain("showEmail", Case.Insensitive);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-3/S8")]
    public async Task Put_StaleVersion_Is409ListingModified()
    {
        var stored = ManageListingFixture.StoredListing(photos: 1);
        _fixture.WithRow(stored).WithTransaction(stored);
        var fields = EditFields();
        fields["version"] = Convert.ToBase64String([9, 9, 9]);

        var result = await Put(await MultipartRequest.BuildAsync(fields));

        var problem = result.ShouldBeOfType<ProblemHttpResult>();
        problem.StatusCode.ShouldBe(409);
        problem.ProblemDetails.Type.ShouldBe(MainProblems.TypeOf(DomainErrorCodes.ListingModified));
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-3/S5")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Put_NotTheOwnerOrNoUser_Is404Or401(bool anonymous)
    {
        var stored = ManageListingFixture.StoredListing(authorId: Guid.Parse("99999999-9999-9999-9999-999999999999"));
        _fixture.WithRow(stored);
        var context = await MultipartRequest.BuildAsync(EditFields());

        var result = await Put(context, anonymous ? _nobody : null);

        result.ShouldBeOfType<ProblemHttpResult>().StatusCode.ShouldBe(anonymous ? 401 : 404);
    }

    [Fact]
    public async Task Put_WithoutEmailClaim_Is401BecauseTheAuthorSnapshotNeedsIt()
    {
        var result = await Put(await MultipartRequest.BuildAsync(EditFields()), MultipartRequest.Principal(email: null));

        result.ShouldBeOfType<ProblemHttpResult>().StatusCode.ShouldBe(401);
    }

    [Fact]
    public async Task Put_NotMultipart_Is415()
    {
        var context = new DefaultHttpContext();
        context.Request.ContentType = "application/json";

        (await Put(context)).ShouldBeOfType<ProblemHttpResult>().StatusCode.ShouldBe(415);
    }

    [Theory]
    [InlineData("version", "")]
    [InlineData("version", "%%%")]
    [InlineData("occurredOn", "yesterday")]
    [InlineData("latitude", "north")]
    [InlineData("radiusMetres", "x")]
    [InlineData("size", "Huge")]
    public async Task Put_UnparsableField_Is400AndTheValueIsNeverEchoed(string field, string value)
    {
        var fields = EditFields();
        fields[field] = value;

        var result = await Put(await MultipartRequest.BuildAsync(fields));

        var problem = result.ShouldBeOfType<ValidationProblem>();
        problem.StatusCode.ShouldBe(400);
        System.Text.Json.JsonSerializer.Serialize(problem.ProblemDetails).ShouldNotContain(value is "" ? "\u0001" : value);
    }

    [Fact]
    public async Task Put_BadRemovePhotoId_Is400()
    {
        var result = await Put(await MultipartRequest.BuildAsync(EditFields(), repeated: [new("removePhotoIds", "not-a-guid")]));

        var errors = result.ShouldBeOfType<ValidationProblem>().ProblemDetails.Errors;
        errors["removePhotoIds"].ShouldBe([DomainErrorCodes.RemovePhotoIdsInvalid]);
    }

    // ---- close / reopen / delete ----

    [Fact]
    [Trait("AC", "FEAT-005/US-3/S2")]
    public async Task Close_ValidReason_Is200AndClosed()
    {
        var stored = ManageListingFixture.StoredListing();
        _fixture.WithTransaction(stored);
        var handler = new CloseListingHandler(new CloseListingValidator(), _fixture.UnitOfWork.Object, _fixture.Listings.Object, _fixture.Lifecycle.Object, _fixture.Outbox.Object, _fixture.Signal.Object, _fixture.FanOut(), _fixture.Time, new FakeLogger<CloseListingHandler>());

        var result = await ManageListingEndpoints.CloseAsync(
            ListingBuilder.ListingId, new CloseListingRequest("reunited"), MultipartRequest.Principal(), handler, TestContext.Current.CancellationToken);

        var body = result.ShouldBeOfType<Ok<ListingDetailsResponse>>().Value.ShouldNotBeNull();
        body.Status.ShouldBe(ListingStatus.Closed);
        body.CloseReason.ShouldBe(CloseReason.Reunited);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Other,Reunited")]
    [InlineData("7")]
    [InlineData("Because")]
    public async Task Close_BadReason_Is400WithTheReasonCode(string? reason)
    {
        var handler = new CloseListingHandler(new CloseListingValidator(), _fixture.UnitOfWork.Object, _fixture.Listings.Object, _fixture.Lifecycle.Object, _fixture.Outbox.Object, _fixture.Signal.Object, _fixture.FanOut(), _fixture.Time, new FakeLogger<CloseListingHandler>());

        var result = await ManageListingEndpoints.CloseAsync(
            ListingBuilder.ListingId, new CloseListingRequest(reason), MultipartRequest.Principal(), handler, TestContext.Current.CancellationToken);

        var errors = result.ShouldBeOfType<ValidationProblem>().ProblemDetails.Errors;
        errors["reason"].ShouldBe([DomainErrorCodes.ReasonInvalid]);
        _fixture.UnitOfWork.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-3/S5")]
    public async Task Close_Anonymous_Is401_AndNotTheOwner_Is404()
    {
        var handler = new CloseListingHandler(new CloseListingValidator(), _fixture.UnitOfWork.Object, _fixture.Listings.Object, _fixture.Lifecycle.Object, _fixture.Outbox.Object, _fixture.Signal.Object, _fixture.FanOut(), _fixture.Time, new FakeLogger<CloseListingHandler>());

        (await ManageListingEndpoints.CloseAsync(ListingBuilder.ListingId, new CloseListingRequest("Other"), _nobody, handler, TestContext.Current.CancellationToken))
            .ShouldBeOfType<ProblemHttpResult>().StatusCode.ShouldBe(401);

        _fixture.WithTransaction(ManageListingFixture.StoredListing(authorId: Guid.Parse("99999999-9999-9999-9999-999999999999")));
        (await ManageListingEndpoints.CloseAsync(ListingBuilder.ListingId, new CloseListingRequest("Other"), MultipartRequest.Principal(), handler, TestContext.Current.CancellationToken))
            .ShouldBeOfType<ProblemHttpResult>().StatusCode.ShouldBe(404);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-3/S4")]
    public async Task Reopen_ClosedListing_Is200_AndAnActiveOneIs409NotClosed()
    {
        var stored = ManageListingFixture.StoredListing();
        stored.Close(CloseReason.Other, ListingBuilder.Now);
        _fixture.WithTransaction(stored);
        _fixture.Quota.Setup(q => q.GetAsync(ListingBuilder.AuthorId, It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).ReturnsAsync(new ListingQuota(0, null, 1));
        var handler = new ReopenListingHandler(
            _fixture.UnitOfWork.Object, _fixture.Listings.Object, _fixture.Quota.Object, _fixture.Outbox.Object, _fixture.Signal.Object, _fixture.Time, Options.Create(_fixture.Options), new FakeLogger<ReopenListingHandler>());

        var ok = await ManageListingEndpoints.ReopenAsync(ListingBuilder.ListingId, MultipartRequest.Principal(), handler, TestContext.Current.CancellationToken);
        var again = await ManageListingEndpoints.ReopenAsync(ListingBuilder.ListingId, MultipartRequest.Principal(), handler, TestContext.Current.CancellationToken);

        ok.ShouldBeOfType<Ok<ListingDetailsResponse>>().Value!.Status.ShouldBe(ListingStatus.Active);
        again.ShouldBeOfType<ProblemHttpResult>().ProblemDetails.Type.ShouldBe(MainProblems.TypeOf(DomainErrorCodes.ListingNotClosed));
        (await ManageListingEndpoints.ReopenAsync(ListingBuilder.ListingId, _nobody, handler, TestContext.Current.CancellationToken))
            .ShouldBeOfType<ProblemHttpResult>().StatusCode.ShouldBe(401);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-3/S5")]
    public async Task Delete_OwnListing_Is204_AndTheSecondCallIs404()
    {
        var stored = ManageListingFixture.StoredListing(photos: 1);
        _fixture.WithTransaction(stored).WithDeletes();
        var handler = new DeleteListingHandler(_fixture.UnitOfWork.Object, _fixture.Listings.Object, _fixture.Lifecycle.Object, _fixture.Store.Object, _fixture.Outbox.Object, _fixture.Signal.Object, _fixture.FanOut(), _fixture.Time, new FakeLogger<DeleteListingHandler>());

        var first = await ManageListingEndpoints.DeleteAsync(ListingBuilder.ListingId, MultipartRequest.Principal(), handler, TestContext.Current.CancellationToken);
        var second = await ManageListingEndpoints.DeleteAsync(ListingBuilder.ListingId, MultipartRequest.Principal(), handler, TestContext.Current.CancellationToken);

        first.ShouldBeOfType<NoContent>();
        second.ShouldBeOfType<ProblemHttpResult>().StatusCode.ShouldBe(404);
        (await ManageListingEndpoints.DeleteAsync(ListingBuilder.ListingId, _nobody, handler, TestContext.Current.CancellationToken))
            .ShouldBeOfType<ProblemHttpResult>().StatusCode.ShouldBe(401);
    }

    [Theory]
    [InlineData("Reunited", CloseReason.Reunited)]
    [InlineData("foundelsewhere", CloseReason.FoundElsewhere)]
    [InlineData(" NoLongerSearching ", CloseReason.NoLongerSearching)]
    [InlineData("OTHER", CloseReason.Other)]
    public void ParseReason_AcceptsTheNamesOnly(string text, CloseReason expected)
    {
        ManageListingEndpoints.ParseReason(text).ShouldBe(expected);
    }
}
