using System.Text.Json;
using Main.Application.ContactRequests;
using Main.Domain.ContactRequests;
using Main.Domain.Listings;

namespace Main.UnitTests.ContactRequests;

/// <summary>The views per viewer (FEAT-011 T12, A6, BR-9): the requester never learns decline vs expiry, nothing leaks into a card.</summary>
public sealed class ContactRequestViewMapperTests
{
    private static readonly DateTimeOffset _now = new(2026, 10, 28, 10, 0, 0, TimeSpan.Zero);
    private static readonly JsonSerializerOptions _json = Options();

    private static JsonSerializerOptions Options()
    {
        // The API registers this converter for all enums (JsonSetup).
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        options.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter());
        return options;
    }

    internal static ContactCardRow Card(Guid? id = null, bool available = true) => new(
        id ?? Guid.NewGuid(), "Found cat - Antakalnis", ListingType.Found, Species.Cat, "Antakalnis", new DateOnly(2026, 10, 14), false, Guid.NewGuid(), available);

    internal static ContactRequestRow Row(
        ContactRequestStatus status = ContactRequestStatus.Open,
        CancelReason? reason = null,
        DateTimeOffset? closedAt = null,
        DateTimeOffset? expiresAt = null,
        ContactCardRow? target = null,
        int attached = 2) => new(
        Guid.NewGuid(),
        Guid.NewGuid(),
        Guid.NewGuid(),
        status,
        reason,
        _now.AddDays(-1),
        expiresAt ?? _now.AddDays(6),
        closedAt,
        target ?? Card(),
        attached);

    [Theory]
    [InlineData(ContactRequestStatus.Declined)]
    [InlineData(ContactRequestStatus.Expired)]
    [InlineData(ContactRequestStatus.Cancelled)]
    [Trait("AC", "FEAT-011/US-2/A6")]
    public void Requester_SeesNotAccepted_ForDeclinedExpiredAndForeignCancellations(ContactRequestStatus status)
    {
        var row = Row(status, status == ContactRequestStatus.Cancelled ? CancelReason.TargetUnavailable : null, closedAt: _now.AddHours(-3));

        ContactRequestViewMapper.StatusFor(ContactBox.Sent, row, _now).ShouldBe(ContactStatusView.NotAccepted);
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-2/A6")]
    public void Requester_SeesAttachmentsUnavailableAsNotAccepted_AndOwnWithdrawalAsWithdrawn()
    {
        ContactRequestViewMapper.StatusFor(ContactBox.Sent, Row(ContactRequestStatus.Cancelled, CancelReason.AttachmentsUnavailable, _now), _now)
            .ShouldBe(ContactStatusView.NotAccepted);
        ContactRequestViewMapper.StatusFor(ContactBox.Sent, Row(ContactRequestStatus.Cancelled, CancelReason.Withdrawn, _now), _now)
            .ShouldBe(ContactStatusView.Withdrawn);
        ContactRequestViewMapper.StatusFor(ContactBox.Sent, Row(ContactRequestStatus.Accepted, closedAt: _now), _now).ShouldBe(ContactStatusView.Accepted);
        ContactRequestViewMapper.StatusFor(ContactBox.Sent, Row(), _now).ShouldBe(ContactStatusView.Open);
    }

    [Theory]
    [InlineData(ContactRequestStatus.Open, ContactStatusView.Open)]
    [InlineData(ContactRequestStatus.Accepted, ContactStatusView.Accepted)]
    [InlineData(ContactRequestStatus.Declined, ContactStatusView.Declined)]
    [InlineData(ContactRequestStatus.Expired, ContactStatusView.Expired)]
    [InlineData(ContactRequestStatus.Cancelled, ContactStatusView.Cancelled)]
    [Trait("AC", "FEAT-011/US-2/A6")]
    public void Author_SeesTheStoredStatus(ContactRequestStatus status, ContactStatusView expected)
    {
        var row = Row(status, status == ContactRequestStatus.Cancelled ? CancelReason.Withdrawn : null, closedAt: status == ContactRequestStatus.Open ? null : _now.AddHours(-1));

        ContactRequestViewMapper.StatusFor(ContactBox.Received, row, _now).ShouldBe(expected);
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-2/BR-5")]
    public void AnOverdueOpenRequest_IsExpiredForTheAuthor_AndNotAcceptedForTheRequester_AtTheExpiryMinute()
    {
        var row = Row(expiresAt: _now);

        ContactRequestViewMapper.StatusFor(ContactBox.Received, row, _now).ShouldBe(ContactStatusView.Expired);
        ContactRequestViewMapper.StatusFor(ContactBox.Sent, row, _now).ShouldBe(ContactStatusView.NotAccepted);
        ContactRequestViewMapper.StatusFor(ContactBox.Received, row, _now.AddTicks(-1)).ShouldBe(ContactStatusView.Open);
        ContactRequestViewMapper.AuthorClosedAt(row, _now).ShouldBe(_now);
        ContactRequestViewMapper.AuthorClosedAt(row, _now.AddTicks(-1)).ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-2/A6")]
    public void TheRequesterShapes_NeverCarryClosedAtOrAttachedCount()
    {
        var closed = Row(ContactRequestStatus.Declined, closedAt: _now.AddHours(-2));

        var sent = ContactRequestViewMapper.ListItem(closed, ContactBox.Sent, _now);
        var received = ContactRequestViewMapper.ListItem(closed, ContactBox.Received, _now);

        sent.ClosedAt.ShouldBeNull();
        sent.AttachedCount.ShouldBeNull();
        sent.Box.ShouldBe("sent");
        JsonSerializer.Serialize(sent, _json).ShouldNotContain("closedAt");
        received.ClosedAt.ShouldBe(_now.AddHours(-2));
        received.AttachedCount.ShouldBe(2);
        received.Box.ShouldBe("received");
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-2/A6")]
    public void TheRequesterDetail_HasNoClosedAtAndNoAttached_TheAuthorDetailAlwaysHasAttached()
    {
        var row = new ContactRequestDetailRow(Row(ContactRequestStatus.Expired, closedAt: _now.AddDays(-1)), []);

        var sent = ContactRequestViewMapper.Detail(row, ContactBox.Sent, _now);
        var received = ContactRequestViewMapper.Detail(row, ContactBox.Received, _now);

        sent.Box.ShouldBe("sent");
        sent.Attached.ShouldBeNull();
        sent.ClosedAt.ShouldBeNull();
        var sentJson = JsonSerializer.Serialize(sent, _json);
        sentJson.ShouldNotContain("attached");
        sentJson.ShouldNotContain("closedAt");
        received.Box.ShouldBe("received");
        received.Attached.ShouldNotBeNull().ShouldBeEmpty();
        JsonSerializer.Serialize(received, _json).ShouldContain("\"attached\":[]");
        received.ClosedAt.ShouldNotBeNull();
        received.Status.ShouldBe(ContactStatusView.Expired);
        sent.Status.ShouldBe(ContactStatusView.NotAccepted);
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-1/BR-9")]
    public void ACard_HoldsPublicFieldsOnly()
    {
        var view = ContactRequestViewMapper.Card(Card());
        var json = JsonSerializer.Serialize(view, _json);

        view.Available.ShouldBeTrue();
        json.ShouldContain("\"title\"");
        json.ShouldContain("\"areaText\"");
        json.ShouldContain("\"thumbnailPhotoId\"");
        foreach (var forbidden in new[] { "author", "latitude", "longitude", "location", "chip", "description", "email", "phone", "version" })
        {
            json.ToLowerInvariant().ShouldNotContain(forbidden);
        }
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-2/BR-16")]
    public void AnUnavailableListing_IsOnlyItsIdAndAvailableFalse()
    {
        var id = Guid.NewGuid();

        var view = ContactRequestViewMapper.Card(Card(id, available: false));
        var json = JsonSerializer.Serialize(view, _json);

        view.ShouldBe(new ContactCardView(id, null, null, null, null, null, null, null, false));
        json.ShouldBe($"{{\"id\":\"{id}\",\"available\":false}}");
    }

    [Fact]
    public void TheJson_UsesCamelCaseNamesAndEnumNames()
    {
        var item = ContactRequestViewMapper.ListItem(Row(), ContactBox.Received, _now);

        var json = JsonSerializer.Serialize(item, _json);

        json.ShouldContain("\"status\":\"Open\"");
        json.ShouldContain("\"box\":\"received\"");
        json.ShouldContain("\"type\":\"Found\"");
        json.ShouldContain("\"species\":\"Cat\"");
        json.ShouldContain("\"occurredOn\":\"2026-10-14\"");
        json.ShouldContain("\"attachedCount\":2");
        json.ShouldNotContain("emailDelivery");
    }

    [Fact]
    public void BoxNames_AreTheWordsOfTheApi()
    {
        ContactRequestViewMapper.BoxName(ContactBox.Received).ShouldBe("received");
        ContactRequestViewMapper.BoxName(ContactBox.Sent).ShouldBe("sent");
    }
}
