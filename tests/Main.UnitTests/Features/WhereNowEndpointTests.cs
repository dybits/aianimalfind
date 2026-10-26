using System.Security.Claims;
using System.Text.Json;
using Main.Api.Features.Listings;
using Main.Api.Features.MyListings;
using Main.Application.Abstractions;
using Main.Application.Listings.Details;
using Main.Application.Listings.Mine;
using Main.Domain.Listings;
using Main.UnitTests.TestSupport;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Options;
using Moq;

namespace Main.UnitTests.Features;

/// <summary>Where-now on the wire (FEAT-008 US-4): the form fields, the 400 codes, and the response shapes (called as methods).</summary>
public sealed class WhereNowEndpointTests : IDisposable
{
    private static readonly Guid _new1 = Guid.Parse("eeeeeeee-0000-0000-0000-000000000001");

    private readonly CreateListingFixture _create = new();
    private readonly ManageListingFixture _manage = new();

    public void Dispose()
    {
        _create.Dispose();
        _manage.Dispose();
    }

    private async Task<IResult> PostAsync(Action<Dictionary<string, string>>? change = null, int photos = 1)
    {
        var fields = MultipartRequest.ValidFields();
        change?.Invoke(fields);
        var context = await MultipartRequest.BuildAsync(fields, photos);
        return await CreateListingEndpoint.HandleAsync(
            context.Request,
            MultipartRequest.Principal(),
            _create.Handler(),
            Options.Create(_create.Options),
            TestContext.Current.CancellationToken);
    }

    private async Task<IResult> PutAsync(Listing stored, Action<Dictionary<string, string>> change)
    {
        var fields = new Dictionary<string, string>
        {
            ["version"] = Convert.ToBase64String(ManageListingFixture.Version),
            ["occurredOn"] = "2026-10-14",
            ["areaText"] = "Vilnius, Zverynas",
            ["latitude"] = "54.7234",
            ["longitude"] = "25.3321",
            ["radiusMetres"] = "600",
        };
        change(fields);
        var context = await MultipartRequest.BuildAsync(fields);
        return await EditListingEndpoint.HandleAsync(
            stored.Id,
            context.Request,
            MultipartRequest.Principal(),
            _manage.EditHandler(),
            Options.Create(_manage.Options),
            TestContext.Current.CancellationToken);
    }

    private static string Errors(IResult result, string field) =>
        string.Join(',', result.ShouldBeOfType<ValidationProblem>().ProblemDetails.Errors[field]);

    // ---- create ----

    [Fact]
    [Trait("AC", "FEAT-008/US-4/S2")]
    public async Task Post_FoundAtAShelter_Is201AndTheResponseCarriesKindAndName()
    {
        _create.WithQuota().WithIds(1).WithProcessedPhotos().WithUploads().WithTransaction();

        var result = await PostAsync(fields =>
        {
            fields["whereNow"] = "Shelter";
            fields["whereNowName"] = "  Vilnius city shelter ";
        });

        var body = result.ShouldBeOfType<Created<ListingDetailsResponse>>().Value.ShouldNotBeNull();
        body.WhereNow.ShouldBe(new WhereNowResponse(WhereNowKind.Shelter, "Vilnius city shelter"));
        _create.Added.Single().WhereNowName.ShouldBe("Vilnius city shelter");
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-4/S1")]
    public async Task Post_WithFinder_DropsTheNameAndTheJsonHasNoName()
    {
        _create.WithQuota().WithIds(1).WithProcessedPhotos().WithUploads().WithTransaction();

        var result = await PostAsync(fields => fields["whereNowName"] = "My street 5");

        var body = result.ShouldBeOfType<Created<ListingDetailsResponse>>().Value.ShouldNotBeNull();
        body.WhereNow.ShouldBe(new WhereNowResponse(WhereNowKind.WithFinder, null));
        var json = JsonSerializer.Serialize(body, JsonForTests.Options);
        json.ShouldContain("\"whereNow\":{\"kind\":\"WithFinder\"}");
        json.ShouldNotContain("My street");
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-4/S1")]
    public async Task Post_FoundWithoutWhereNow_Is400Required()
    {
        Errors(await PostAsync(fields => fields.Remove("whereNow")), "whereNow").ShouldBe("whereNow.required");
    }

    [Theory]
    [Trait("AC", "FEAT-008/US-4/S1")]
    [InlineData("Garage")]
    [InlineData("2")]
    [InlineData("Shelter,VetClinic")]
    public async Task Post_UnknownKind_Is400InvalidAndNotEchoed(string value)
    {
        var result = await PostAsync(fields => fields["whereNow"] = value);

        Errors(result, "whereNow").ShouldBe("whereNow.invalid");
        JsonSerializer.Serialize(result.ShouldBeOfType<ValidationProblem>().ProblemDetails).ShouldNotContain("Garage");
    }

    [Theory]
    [Trait("AC", "FEAT-008/US-4/S3")]
    [InlineData("", "whereNowName.required")]
    [InlineData("a", "whereNowName.length")]
    [InlineData("a‮b", "whereNowName.unsafe-characters")]
    public async Task Post_ClinicNameProblems_AreStableCodes(string name, string code)
    {
        var result = await PostAsync(fields =>
        {
            fields["whereNow"] = "VetClinic";
            fields["whereNowName"] = name;
        });

        Errors(result, "whereNowName").ShouldBe(code);
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-4/S9")]
    public async Task Post_LostWithWhereNow_Is400NotAllowed()
    {
        var result = await PostAsync(fields => fields["type"] = "Lost", photos: 0);

        Errors(result, "whereNow").ShouldBe("whereNow.not-allowed");
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-4/S4")]
    public async Task Post_SightingWithWhereNow_Is400NotAllowed()
    {
        var result = await PostAsync(fields => fields["sightingOnly"] = "true");

        Errors(result, "whereNow").ShouldBe("whereNow.not-allowed");
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-4/S5")]
    public async Task Post_SightingWithoutAPhoto_Is400AndWithOneIs201WithoutWhereNow()
    {
        var rejected = await PostAsync(
            fields =>
            {
                fields["sightingOnly"] = "true";
                fields.Remove("whereNow");
            },
            photos: 0);
        Errors(rejected, "photos").ShouldBe("photos.found-needs-one");

        _create.WithQuota().WithIds(1).WithProcessedPhotos().WithUploads().WithTransaction();
        var created = await PostAsync(fields =>
        {
            fields["sightingOnly"] = "true";
            fields.Remove("whereNow");
        });

        var body = created.ShouldBeOfType<Created<ListingDetailsResponse>>().Value.ShouldNotBeNull();
        body.SightingOnly.ShouldBeTrue();
        body.WhereNow.ShouldBeNull();
        JsonSerializer.Serialize(body, JsonForTests.Options).ShouldNotContain("whereNow");
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-4/S11")]
    public async Task Post_Visitor_Is401AndWhereNowIsNeverRead()
    {
        var fields = MultipartRequest.ValidFields();
        var context = await MultipartRequest.BuildAsync(fields, 1);

        var result = await CreateListingEndpoint.HandleAsync(
            context.Request,
            new ClaimsPrincipal(new ClaimsIdentity()),
            _create.Handler(),
            Options.Create(_create.Options),
            TestContext.Current.CancellationToken);

        result.ShouldBeOfType<ProblemHttpResult>().StatusCode.ShouldBe(401);
        _create.Quota.VerifyNoOtherCalls();
    }

    // ---- edit ----

    [Fact]
    [Trait("AC", "FEAT-008/US-4/S8")]
    public async Task Put_ShelterToWithFinder_RemovesTheNameInTheResponse()
    {
        var stored = Listing.Create(ListingBuilder.New(photos: 2, whereNow: WhereNowKind.Shelter, whereNowName: "Vilnius city shelter"), ListingBuilder.Now);
        typeof(Listing).GetProperty(nameof(Listing.Version))!.SetValue(stored, ManageListingFixture.Version);
        _manage.WithRow(stored).WithTransaction(stored).WithChecksPassing().WithDeletes().WithNewIds(_new1);

        var result = await PutAsync(stored, fields => fields["whereNow"] = "WithFinder");

        var body = result.ShouldBeOfType<Ok<ListingDetailsResponse>>().Value.ShouldNotBeNull();
        body.WhereNow.ShouldBe(new WhereNowResponse(WhereNowKind.WithFinder, null));
        stored.WhereNowName.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-4/S9")]
    public async Task Put_LostListingWithWhereNow_Is400NotAllowed()
    {
        var stored = ManageListingFixture.StoredListing(ListingType.Lost, photos: 1);
        _manage.WithRow(stored).WithTransaction(stored);

        var result = await PutAsync(stored, fields => fields["whereNow"] = "WithFinder");

        Errors(result, "whereNow").ShouldBe("whereNow.not-allowed");
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-4/S9")]
    public async Task Put_LostListingWithAOneCharacterName_Is400NotAllowedNotLength()
    {
        var stored = ManageListingFixture.StoredListing(ListingType.Lost, photos: 1);
        _manage.WithRow(stored).WithTransaction(stored);

        var result = await PutAsync(stored, fields =>
        {
            fields["whereNow"] = "Shelter";
            fields["whereNowName"] = "a";
        });

        var errors = result.ShouldBeOfType<ValidationProblem>().ProblemDetails.Errors;
        errors["whereNow"].ShouldBe(["whereNow.not-allowed"]);
        errors.ContainsKey("whereNowName").ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-4/S8")]
    public async Task Put_FoundNotSightingWithoutWhereNow_Is400Required()
    {
        var stored = ManageListingFixture.StoredListing(photos: 1);
        _manage.WithRow(stored).WithTransaction(stored);

        var result = await PutAsync(stored, _ => { });

        Errors(result, "whereNow").ShouldBe("whereNow.required");
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-4/S10")]
    public async Task Put_ListingOfSomeoneElse_Is404AndNothingChanges()
    {
        var stored = ManageListingFixture.StoredListing(authorId: Guid.Parse("99999999-9999-9999-9999-999999999999"));
        _manage.WithRow(stored);

        var result = await PutAsync(stored, fields => fields["whereNow"] = "WithFinder");

        result.ShouldBeOfType<ProblemHttpResult>().StatusCode.ShouldBe(404);
        stored.WhereNow.ShouldBe(WhereNowKind.WithFinder);
    }

    // ---- read shapes ----

    [Fact]
    [Trait("AC", "FEAT-008/US-4/S2")]
    public void Details_PublicShape_ShowsKindAndNameButNeverMoreThanThat()
    {
        var view = ListingViews.ForPublic(RowBuilder.Public(whereNow: WhereNowKind.VetClinic, whereNowName: "Antakalnis vet clinic"));

        var json = JsonSerializer.Serialize(ListingResponseMapper.ToResponse(view), JsonForTests.Options);

        json.ShouldContain("\"whereNow\":{\"kind\":\"VetClinic\",\"name\":\"Antakalnis vet clinic\"}");
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-4/S12")]
    public void Details_LegacyRowBackfilledWithFinder_ShowsWithFinderOnly()
    {
        var view = ListingViews.ForPublic(RowBuilder.Public(whereNow: WhereNowKind.WithFinder));

        ListingResponseMapper.ToResponse(view).WhereNow.ShouldBe(new WhereNowResponse(WhereNowKind.WithFinder, null));
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-4/S9")]
    public void Details_LostAndSighting_HaveNoWhereNowMember()
    {
        var lost = ListingViews.ForPublic(RowBuilder.Public());

        JsonSerializer.Serialize(ListingResponseMapper.ToResponse(lost), JsonForTests.Options).ShouldNotContain("whereNow");
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-4/S2")]
    public void Details_StaffView_IncludesWhereNow()
    {
        var row = RowBuilder.Public(whereNow: WhereNowKind.Shelter, whereNowName: "Vilnius city shelter");

        var view = ListingViews.ForStaff(row, RowBuilder.AuthorOnly(), "author@example.com");

        ListingResponseMapper.ToResponse(view).WhereNow.ShouldBe(new WhereNowResponse(WhereNowKind.Shelter, "Vilnius city shelter"));
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-4/S4")]
    public void MyListings_ExposeTheSightingFlagAndWhereNowKind_AndNeverTheName()
    {
        var found = new MyListingSummary(Guid.NewGuid(), "t", ListingType.Found, Species.Cat, ListingStatus.Active, "a", new DateOnly(2026, 10, 14), null, null, ListingBuilder.Now, null, false, WhereNowKind.Shelter);
        var sighting = found with { SightingOnly = true, WhereNowKind = null };
        var page = MyListingsPageResponse.From(new MyListingsView([found, sighting], 1, 20, 2));

        page.Items[0].WhereNowKind.ShouldBe(WhereNowKind.Shelter);
        page.Items[1].SightingOnly.ShouldBeTrue();
        var json = JsonSerializer.Serialize(page, JsonForTests.Options);
        json.ShouldContain("\"whereNowKind\":\"Shelter\"");
        json.ShouldContain("\"sightingOnly\":true");
        json.Split("whereNowKind").Length.ShouldBe(2); // present once (the sighting has none)
        json.ShouldNotContain("whereNowName");
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-4/S4")]
    public async Task MyListingsHandler_PassesTheSightingFlagAndKindThrough()
    {
        var queries = new Mock<IListingQueries>(MockBehavior.Strict);
        queries.Setup(q => q.GetMyListingsAsync(ListingBuilder.AuthorId, 1, 20, It.IsAny<CancellationToken>())).ReturnsAsync(new MyListingsPage(
            [new MyListingRow(Guid.NewGuid(), "t", ListingType.Found, Species.Cat, ListingStatus.Active, "a", new DateOnly(2026, 10, 14), null, null, ListingBuilder.Now, null, true, null)], 1));
        var handler = new GetMyListingsHandler(new GetMyListingsValidator(), queries.Object);

        var result = await handler.HandleAsync(new GetMyListingsQuery(ListingBuilder.AuthorId, 1, 20), TestContext.Current.CancellationToken);

        result.Value.Items.Single().SightingOnly.ShouldBeTrue();
    }
}
