using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Nodes;
using Main.Api.Features.Listings;
using Main.Application.Listings;
using Main.Application.Listings.ChipMatching;
using Main.Application.Listings.Details;
using Main.Domain.Listings;
using Main.UnitTests.TestSupport;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Options;
using Moq;

namespace Main.UnitTests.Features;

/// <summary>FEAT-017 D1: <c>chipMatchFound</c> is present on create and edit, absent everywhere else, and the shape never tells a match from no match.</summary>
public sealed class ChipMatchFoundShapeTests : IDisposable
{
    private static readonly ChipCounterpartRow _row = new(Guid.NewGuid(), "Found cat - Antakalnis", ListingType.Found, Species.Cat, new DateOnly(2026, 10, 14), "Antakalnis", 54.7, 25.3, null, null);

    private readonly CreateListingFixture _create = new();
    private readonly ManageListingFixture _manage = new();

    public void Dispose()
    {
        _create.Dispose();
        _manage.Dispose();
    }

    private static JsonObject Json(ListingDetailsResponse response) =>
        JsonSerializer.SerializeToNode(response, JsonForTests.Options)!.AsObject();

    private async Task<ListingDetailsResponse> PostAsync(bool match)
    {
        _create.WithQuota().WithIds(0).WithTransaction();
        _create.ChipQueries.Setup(q => q.FindForRedirectAsync(It.IsAny<Guid>(), It.IsAny<ListingType>(), It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(match ? new ChipCounterpartRows([_row], false) : ChipCounterpartRows.Empty);

        var fields = MultipartRequest.ValidFields();
        fields["type"] = "Lost";
        fields.Remove("whereNow");
        fields["chipNumber"] = "981 020 000 123 456";
        var context = await MultipartRequest.BuildAsync(fields, photos: 0);
        var result = await CreateListingEndpoint.HandleAsync(
            context.Request,
            MultipartRequest.Principal(),
            _create.Handler(),
            Options.Create(_create.Options),
            TestContext.Current.CancellationToken);
        return result.ShouldBeOfType<Created<ListingDetailsResponse>>().Value.ShouldNotBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-7/S1")]
    public async Task Post_ResponseAlwaysCarriesChipMatchFound()
    {
        var json = Json(await PostAsync(match: false));

        json.ContainsKey("chipMatchFound").ShouldBeTrue();
        json["chipMatchFound"]!.GetValue<bool>().ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-3/S1")]
    public async Task Put_ResponseAlwaysCarriesChipMatchFound()
    {
        var stored = ManageListingFixture.StoredListing(ListingType.Lost, photos: 0);
        _manage.WithRow(stored).WithTransaction(stored);
        var fields = new Dictionary<string, string>
        {
            ["version"] = Convert.ToBase64String(ManageListingFixture.Version),
            ["occurredOn"] = "2026-10-14",
            ["areaText"] = "Vilnius, Zverynas",
            ["latitude"] = "54.7234",
            ["longitude"] = "25.3321",
            ["radiusMetres"] = "600",
            ["description"] = "Updated text",
        };

        var result = await EditListingEndpoint.HandleAsync(
            ListingBuilder.ListingId,
            (await MultipartRequest.BuildAsync(fields)).Request,
            MultipartRequest.Principal(),
            _manage.EditHandler(),
            Options.Create(_manage.Options),
            TestContext.Current.CancellationToken);

        var json = Json(result.ShouldBeOfType<Ok<ListingDetailsResponse>>().Value.ShouldNotBeNull());
        json["chipMatchFound"]!.GetValue<bool>().ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-7/S1")]
    public void Get_ResponseHasNoChipMatchFoundMember()
    {
        var listing = Listing.Create(ListingBuilder.New(chip: "981020000123456"), ListingBuilder.Now);

        var json = Json(ListingResponseMapper.ToResponse(ListingViews.ForAuthor(listing)));

        json.ContainsKey("chipMatchFound").ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-7/S1")]
    public async Task Post_ShapeIsIdenticalForMatchAndNoMatch()
    {
        var withMatch = Json(await PostAsync(match: true));
        var without = Json(await PostAsync(match: false));

        withMatch["chipMatchFound"]!.GetValue<bool>().ShouldBeTrue();
        without["chipMatchFound"]!.GetValue<bool>().ShouldBeFalse();
        Shape(withMatch).ShouldBe(Shape(without), ignoreOrder: true, customMessage: "only the boolean value may differ");
    }

    private static List<(string Name, JsonValueKind Kind)> Shape(JsonObject json) =>
        [.. json.Select(p => (p.Key, p.Value!.GetValueKind() is JsonValueKind.True or JsonValueKind.False ? JsonValueKind.True : p.Value!.GetValueKind()))];
}
