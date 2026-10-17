using System.Text.Json;
using System.Text.Json.Nodes;
using Main.Api.Features.Listings;
using Main.Application.Listings.Details;
using Main.Domain.Listings;
using Main.UnitTests.TestSupport;

namespace Main.UnitTests.Security;

/// <summary>
/// The public JSON of a listing is checked as text: for a full row (chip number, shared email and phone, exact point stored) it must
/// not contain the author's id, an email, the exact coordinates, the chip number, a phone number or any author-only member name.
/// </summary>
public sealed class PublicShapeLeakTests
{
    private static readonly string[] _authorOnlyMembers =
    [
        "exactLocation", "chipNumber", "closeReason", "closedAt", "removal", "version", "authorId", "authorEmail", "contactSettings", "phone", "email",
    ];

    private static string PublicJson(ListingDetailsView? view = null) =>
        JsonSerializer.Serialize(ListingResponseMapper.ToResponse(view ?? ListingViews.ForPublic(RowBuilder.Public(emailShared: true, phoneShared: true))), JsonForTests.Options);

    private static string AuthorJson() =>
        JsonSerializer.Serialize(ListingResponseMapper.ToResponse(ListingViews.ForAuthor(RowBuilder.Public(emailShared: true, phoneShared: true), RowBuilder.AuthorOnly())), JsonForTests.Options);

    [Fact]
    [Trait("AC", "FEAT-005/US-2/S7")]
    [Trait("AC", "FEAT-005/BR-4")]
    [Trait("AC", "FEAT-005/BR-6")]
    public void PublicJson_ContainsNoAuthorIdEmailExactCoordinatesChipNumberOrPhone()
    {
        var json = PublicJson();

        json.ShouldNotContain(ListingBuilder.AuthorId.ToString());
        json.ShouldNotContain("@");
        json.ShouldNotContain("54.723412", customMessage: "the exact latitude");
        json.ShouldNotContain("25.332187", customMessage: "the exact longitude");
        json.ShouldNotContain("985112345678901");
        json.ShouldNotContain("+370");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-2/S7")]
    public void PublicJson_HasNoAuthorOnlyMemberAtAll()
    {
        var root = JsonNode.Parse(PublicJson())!.AsObject();

        foreach (var member in _authorOnlyMembers)
        {
            root.ContainsKey(member).ShouldBeFalse(member);
        }

        root["contactShared"]!.AsObject().Select(pair => pair.Key).ShouldBe(["email", "phone"]);
        root["contactShared"]!["email"]!.GetValue<bool>().ShouldBeTrue();
        root["hasChip"]!.GetValue<bool>().ShouldBeTrue();
        root["viewer"]!["isAuthor"]!.GetValue<bool>().ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-2/S7")]
    public void PublicJson_ShowsOnlyTheApproximatePointAndNeverASmallerRadius()
    {
        var root = JsonNode.Parse(PublicJson(ListingViews.ForPublic(RowBuilder.Public(radiusMetres: 50))))!.AsObject();

        root["approximateLocation"]!["latitude"]!.GetValue<double>().ShouldBe(54.7233);
        root["approximateLocation"]!["radiusMetres"]!.GetValue<int>().ShouldBe(300);
    }

    [Fact]
    [Trait("AC", "FEAT-005/BR-4")]
    public void AuthorJson_HasTheExactPointChipNumberAndVersion()
    {
        var root = JsonNode.Parse(AuthorJson())!.AsObject();

        root["exactLocation"]!["latitude"]!.GetValue<double>().ShouldBe(54.723412);
        root["chipNumber"]!.GetValue<string>().ShouldBe("985112345678901");
        root["version"]!.GetValue<string>().ShouldNotBeNullOrEmpty();
        root["viewer"]!["isAuthor"]!.GetValue<bool>().ShouldBeTrue();
        root.ContainsKey("authorId").ShouldBeFalse("not even the author's view carries the account id");
        AuthorJson().ShouldNotContain("@");
    }

    [Fact]
    [Trait("AC", "FEAT-005/BR-4")]
    public void AuthorJson_OmitsCloseAndRemovalMembersWhenThereAreNone()
    {
        var root = JsonNode.Parse(AuthorJson())!.AsObject();

        root.ContainsKey("closeReason").ShouldBeFalse();
        root.ContainsKey("closedAt").ShouldBeFalse();
        root.ContainsKey("removal").ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-005/BR-4")]
    public void AuthorJson_ShowsTheRemovalReasonAndTheCloseReasonWhenSet()
    {
        var closed = ListingResponseMapper.ToResponse(ListingViews.ForAuthor(RowBuilder.Public(ListingStatus.Closed), RowBuilder.AuthorOnly(closeReason: CloseReason.FoundElsewhere)));
        var removed = ListingResponseMapper.ToResponse(ListingViews.ForAuthor(RowBuilder.Public(ListingStatus.Removed), RowBuilder.AuthorOnly(removalReason: "Offensive content")));

        closed.CloseReason.ShouldBe(CloseReason.FoundElsewhere);
        closed.ClosedAt.ShouldNotBeNull();
        removed.Removal.ShouldNotBeNull().Reason.ShouldBe("Offensive content");
        JsonSerializer.Serialize(closed, JsonForTests.Options).ShouldContain("\"closeReason\":\"FoundElsewhere\"");
    }

    [Fact]
    public void EnumsTravelAsNames()
    {
        var json = PublicJson();

        json.ShouldContain("\"type\":\"Found\"");
        json.ShouldContain("\"species\":\"Cat\"");
        json.ShouldContain("\"status\":\"Active\"");
        json.ShouldContain("\"occurredOn\":\"2026-10-14\"");
    }

    [Fact]
    public void TheResponseTypes_NeverDeclareAnAuthorIdAndOnlyTheListingDetailsCarriesTheStaffOnlyAuthorEmail()
    {
        var types = new[]
        {
            typeof(ListingDetailsResponse), typeof(ApproximateLocationResponse), typeof(ExactLocationResponse), typeof(PhotoResponse),
            typeof(ViewerResponse), typeof(RemovalResponse),
        };

        foreach (var property in types.SelectMany(type => type.GetProperties()))
        {
            property.Name.ShouldNotBe("AuthorId");
            if (property.Name == "AuthorEmail")
            {
                // The staff view only: absent (not null) from every other shape.
                property.DeclaringType.ShouldBe(typeof(ListingDetailsResponse));
                var ignore = property.GetCustomAttributes(typeof(System.Text.Json.Serialization.JsonIgnoreAttribute), inherit: true).Single();
                ((System.Text.Json.Serialization.JsonIgnoreAttribute)ignore).Condition.ShouldBe(System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull);
            }
        }
    }
}
