using System.Text.Json;
using System.Text.Json.Serialization;
using Main.Application.ContactRequests;
using Main.Domain.ContactRequests;
using Main.Domain.Listings;

namespace Main.UnitTests.ContactRequests;

/// <summary>The additive <c>origin</c> of contact request lists and details (FEAT-029 T8).</summary>
public sealed class ContactOriginViewTests
{
    private static readonly DateTimeOffset _now = new(2026, 12, 5, 10, 0, 0, TimeSpan.Zero);
    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);

    private static ContactRequestRow Row(ContactRequestOrigin origin) =>
        new(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), ContactRequestStatus.Open, null, _now, _now.AddDays(7), null,
            new ContactCardRow(Guid.NewGuid(), "T", ListingType.Lost, Species.Cat, "Area", new DateOnly(2026, 12, 1), false, null, true), 1, origin);

    [Theory]
    [InlineData(ContactRequestOrigin.ListingContact, ContactOriginView.ListingContact)]
    [InlineData(ContactRequestOrigin.MatchConfirmation, ContactOriginView.MatchConfirmation)]
    [Trait("AC", "FEAT-029/US-2/S1")]
    public void ListItemAndDetail_CarryTheOrigin_ForBothBoxes(ContactRequestOrigin origin, ContactOriginView expected)
    {
        var row = Row(origin);

        ContactRequestViewMapper.ListItem(row, ContactBox.Received, _now).Origin.ShouldBe(expected);
        ContactRequestViewMapper.ListItem(row, ContactBox.Sent, _now).Origin.ShouldBe(expected);
        ContactRequestViewMapper.Detail(new ContactRequestDetailRow(row, []), ContactBox.Received, _now).Origin.ShouldBe(expected);
        ContactRequestViewMapper.Detail(new ContactRequestDetailRow(row, []), ContactBox.Sent, _now).Origin.ShouldBe(expected);
    }

    [Fact]
    [Trait("AC", "FEAT-029/US-2/S1")]
    public void TheJson_NamesTheOrigin_AsAString()
    {
        var item = ContactRequestViewMapper.ListItem(Row(ContactRequestOrigin.MatchConfirmation), ContactBox.Received, _now);

        JsonSerializer.Serialize(item, _json).ShouldContain("\"origin\":\"MatchConfirmation\"");
    }

    [Fact]
    [Trait("AC", "FEAT-029/US-2/S1")]
    public void ARowBuiltWithoutAnOrigin_IsAListingContact() =>
        ContactRequestViewMapper.OriginView(new ContactRequestRow(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), ContactRequestStatus.Open, null, _now, _now, null, Row(ContactRequestOrigin.ListingContact).Target, 1).Origin)
            .ShouldBe(ContactOriginView.ListingContact);

    [Fact]
    public void TheEnumConverter_IsDeclaredOnTheWireEnum() =>
        typeof(ContactOriginView).GetCustomAttributes(typeof(JsonConverterAttribute), false).ShouldNotBeEmpty();
}
