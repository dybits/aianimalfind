using System.Text.Json;
using Main.Api.Features.Listings;
using Main.Api.Hosting;
using Main.Application.ContactRequests;
using Main.Application.Listings.Details;
using Main.Domain.ContactRequests;
using Main.Domain.Listings;
using Main.UnitTests.TestSupport;
using Microsoft.AspNetCore.Http;

namespace Main.UnitTests.ContactRequests;

/// <summary>
/// QA (FEAT-011 PR 2): the JSON Main writes is read by Web. The nested <c>Wire*</c> classes are verbatim copies of the contact shapes in
/// <c>src/Web/AIAnimalFind.Web/Main/MainWireModels.cs</c> (branch feature/FEAT-011-contact-web) and are read with the options Web uses
/// (<c>JsonSerializerDefaults.Web</c>, no enum converter). If Web's shapes change, update the copies together with the contract
/// (02-architecture.md section 3.1). It also pins the privacy shapes of 3.1: no <c>closedAt</c> and no <c>attached</c> for the requester.
/// </summary>
public sealed class ContactWireCompatibilityTests
{
    private static readonly JsonSerializerOptions _web = new(JsonSerializerDefaults.Web);
    private static readonly DateTimeOffset _now = new(2026, 10, 28, 10, 0, 0, TimeSpan.Zero);
    private static readonly Guid _requestId = Guid.Parse("cccccccc-0000-0000-0000-000000000001");
    private static readonly Guid _target = Guid.Parse("11111111-0000-0000-0000-000000000001");
    private static readonly Guid _own1 = Guid.Parse("22222222-0000-0000-0000-000000000001");
    private static readonly Guid _own2 = Guid.Parse("22222222-0000-0000-0000-000000000002");
    private static readonly Guid _photo = Guid.Parse("33333333-0000-0000-0000-000000000001");

    private static string Json<T>(T value) => JsonSerializer.Serialize(value, JsonForTests.Options);

    private static TWire Read<TMain, TWire>(TMain main) => JsonSerializer.Deserialize<TWire>(Json(main), _web)!;

    private static ContactCardRow CardRow(Guid id, bool available = true) =>
        new(id, "Grey cat, white socks", ListingType.Found, Species.Cat, "Karlin, Prague 8", new DateOnly(2026, 10, 27), true, _photo, available);

    private static ContactRequestRow Row(ContactRequestStatus status, CancelReason? reason = null, DateTimeOffset? closedAt = null) =>
        new(_requestId, Guid.NewGuid(), Guid.NewGuid(), status, reason, _now.AddDays(-1), _now.AddDays(6), closedAt, CardRow(_target), 2);

    // ---- eligibility ----

    [Fact]
    [Trait("AC", "FEAT-011/US-1/S1")]
    public void Eligibility_Available_IsReadByWeb_WithTheCards()
    {
        var wire = Read<ContactEligibility, WireEligibility>(new ContactEligibility(
            ContactEligibilityState.Available, null, null, [ContactRequestViewMapper.Card(CardRow(_own1)), ContactRequestViewMapper.Card(CardRow(_own2))]));

        wire.State.ShouldBe("Available");
        wire.EligibleListings!.Count.ShouldBe(2);
        var card = wire.EligibleListings[0];
        card.Id.ShouldBe(_own1);
        card.Title.ShouldBe("Grey cat, white socks");
        card.Type.ShouldBe("Found");
        card.Species.ShouldBe("Cat");
        card.AreaText.ShouldBe("Karlin, Prague 8");
        card.OccurredOn.ShouldBe(new DateOnly(2026, 10, 27));
        card.SightingOnly.ShouldBeTrue();
        card.ThumbnailPhotoId.ShouldBe(_photo);
        card.Available.ShouldBeTrue();
    }

    [Theory]
    [Trait("AC", "FEAT-011/US-1/S8")]
    [InlineData(ContactEligibilityState.OwnListing)]
    [InlineData(ContactEligibilityState.NotContactable)]
    [InlineData(ContactEligibilityState.NoEligibleListing)]
    [InlineData(ContactEligibilityState.AlreadyShared)]
    [InlineData(ContactEligibilityState.RequestOpen)]
    [InlineData(ContactEligibilityState.CoolDown)]
    [InlineData(ContactEligibilityState.DailyLimit)]
    public void Eligibility_EveryState_IsTheExactNameWebExpects_AndTimesAreReadAsDates(ContactEligibilityState state)
    {
        var at = new DateTimeOffset(2026, 10, 29, 14, 30, 0, TimeSpan.Zero);
        var wire = Read<ContactEligibility, WireEligibility>(new ContactEligibility(state, at.AddDays(-1), at, []));

        wire.State.ShouldBe(state.ToString());
        wire.OpenRequestSentAt.ShouldBe(at.AddDays(-1));
        wire.AvailableAgainAt.ShouldBe(at);
        wire.EligibleListings.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-1/S13")]
    public void Eligibility_StateNames_AreTheSetOfTheContract()
    {
        Enum.GetNames<ContactEligibilityState>().ShouldBe(
            ["Available", "OwnListing", "NotContactable", "NoEligibleListing", "RequestOpen", "CoolDown", "AlreadyShared", "DailyLimit", "EmailNotVerified"],
            ignoreOrder: true);
    }

    // ---- create ----

    [Fact]
    [Trait("AC", "FEAT-011/US-1/S1")]
    public void Created_201Body_IsReadByWeb_AsOpenWithItsTimes()
    {
        var wire = Read<ContactRequestCreated, WireCreated>(new ContactRequestCreated(_requestId, ContactStatusView.Open, _now, _now.AddDays(7)));

        wire.Id.ShouldBe(_requestId);
        wire.Status.ShouldBe("Open");
        wire.CreatedAt.ShouldBe(_now);
        wire.ExpiresAt.ShouldBe(_now.AddDays(7));
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-1/S1")]
    public void WebsRequestBody_BindsToMainsBody_AndIsAcceptedByTheValidatorShape()
    {
        // Web posts { listingId, attachedListingIds, consent, consentVersion } (camelCase, Web defaults).
        var body = JsonSerializer.Serialize(new WireCreateBody(_target, [_own1, _own2], true, 1), _web);

        var parsed = JsonSerializer.Deserialize<Main.Api.Features.ContactRequests.CreateContactRequestBody>(body, JsonForTests.Options);

        parsed!.ListingId.ShouldBe(_target);
        parsed.AttachedListingIds.ShouldBe([_own1, _own2]);
        parsed.Consent.ShouldBeTrue();
        parsed.ConsentVersion.ShouldBe(1);
    }

    // ---- lists ----

    [Fact]
    [Trait("AC", "FEAT-011/US-2/S10")]
    public void SentList_IsReadByWeb_WithTheEnvelope_AndNoClosedAtForAnyEnd()
    {
        var ends = new[]
        {
            Row(ContactRequestStatus.Open),
            Row(ContactRequestStatus.Declined, closedAt: _now.AddHours(-2)),
            Row(ContactRequestStatus.Expired, closedAt: _now.AddDays(-1)),
            Row(ContactRequestStatus.Cancelled, CancelReason.TargetUnavailable, _now.AddHours(-3)),
            Row(ContactRequestStatus.Cancelled, CancelReason.Withdrawn, _now.AddHours(-1)),
            Row(ContactRequestStatus.Accepted, closedAt: _now.AddHours(-4)),
        };
        var page = new ContactRequestPage([.. ends.Select(row => ContactRequestViewMapper.ListItem(row, ContactBox.Sent, _now))], 1, 20, 6);

        var json = Json(page);
        var wire = Read<ContactRequestPage, WirePage>(page);

        json.ShouldNotContain("closedAt");
        json.ShouldNotContain("attachedCount");
        json.ShouldNotContain("Declined");
        json.ShouldNotContain("Expired");
        json.ShouldNotContain("Cancelled");
        wire.Page.ShouldBe(1);
        wire.PageSize.ShouldBe(20);
        wire.Total.ShouldBe(6);
        wire.Items!.Select(item => item.Status).ShouldBe(["Open", "NotAccepted", "NotAccepted", "NotAccepted", "Withdrawn", "Accepted"]);
        wire.Items!.ShouldAllBe(item => item.Box == "sent" && item.ClosedAt == null && item.AttachedCount == null);
        wire.Items![0].Target!.Title.ShouldBe("Grey cat, white socks");
        wire.Items![0].CreatedAt.ShouldBe(_now.AddDays(-1));
        wire.Items![0].ExpiresAt.ShouldBe(_now.AddDays(6));
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-2/S10")]
    public void ReceivedList_IsReadByWeb_WithTheStoredStatus_TheClosingTime_AndTheAttachedCount()
    {
        var declined = ContactRequestViewMapper.ListItem(Row(ContactRequestStatus.Declined, closedAt: _now.AddHours(-2)), ContactBox.Received, _now);
        var page = new ContactRequestPage([declined], 1, 20, 1);

        var wire = Read<ContactRequestPage, WirePage>(page);

        var item = wire.Items!.Single();
        item.Box.ShouldBe("received");
        item.Status.ShouldBe("Declined");
        item.ClosedAt.ShouldBe(_now.AddHours(-2));
        item.AttachedCount.ShouldBe(2);
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-2/S10")]
    public void EmptyList_IsAnEnvelopeWithTotalZero_NotNull()
    {
        var wire = Read<ContactRequestPage, WirePage>(new ContactRequestPage([], 1, 20, 0));

        wire.Items.ShouldNotBeNull();
        wire.Items.ShouldBeEmpty();
        wire.Total.ShouldBe(0);
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-2/S1")]
    public void Summary_IsReadByWeb()
    {
        Read<ContactSummary, WireSummary>(new ContactSummary(3)).ReceivedOpen.ShouldBe(3);
    }

    // ---- detail ----

    [Fact]
    [Trait("AC", "FEAT-011/US-2/S5")]
    public void AuthorDetail_IsReadByWeb_AsTheAuthorView_WithAttachedCards_AndTheClosingTime()
    {
        var detail = ContactRequestViewMapper.Detail(
            new ContactRequestDetailRow(Row(ContactRequestStatus.Declined, closedAt: _now.AddHours(-2)), [CardRow(_own1), CardRow(_own2, available: false)]),
            ContactBox.Received,
            _now);

        var wire = Read<ContactRequestDetail, WireDetail>(detail);

        wire.IsAuthorView.ShouldBeTrue();
        wire.Box.ShouldBe("received");
        wire.Status.ShouldBe("Declined");
        wire.ClosedAt.ShouldBe(_now.AddHours(-2));
        wire.Target!.Id.ShouldBe(_target);
        wire.Attached!.Count.ShouldBe(2);
        wire.Attached[0].Available.ShouldBeTrue();
        wire.Attached[1].Available.ShouldBeFalse();
        wire.Attached[1].Title.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-2/S5")]
    public void AuthorDetail_WithNothingAttachable_StillCarriesAnEmptyAttachedList()
    {
        var detail = ContactRequestViewMapper.Detail(new ContactRequestDetailRow(Row(ContactRequestStatus.Open), []), ContactBox.Received, _now);

        Json(detail).ShouldContain("\"attached\":[]");
        Read<ContactRequestDetail, WireDetail>(detail).Attached.ShouldNotBeNull();
    }

    [Theory]
    [Trait("AC", "FEAT-011/US-2/S2")]
    [InlineData(ContactRequestStatus.Declined, null)]
    [InlineData(ContactRequestStatus.Expired, null)]
    [InlineData(ContactRequestStatus.Cancelled, CancelReason.TargetUnavailable)]
    [InlineData(ContactRequestStatus.Cancelled, CancelReason.AttachmentsUnavailable)]
    public void RequesterDetail_OfAnyNonAcceptedEnd_IsIdentical_NoClosedAt_NoAttached(ContactRequestStatus stored, CancelReason? reason)
    {
        var detail = ContactRequestViewMapper.Detail(
            new ContactRequestDetailRow(Row(stored, reason, _now.AddHours(-2)), [CardRow(_own1)]),
            ContactBox.Sent,
            _now);

        var json = Json(detail);
        var wire = Read<ContactRequestDetail, WireDetail>(detail);

        json.ShouldNotContain("closedAt");
        json.ShouldNotContain("attached");
        json.ShouldNotContain("authorId");
        json.ShouldNotContain("requesterId");
        wire.IsAuthorView.ShouldBeFalse();
        wire.Box.ShouldBe("sent");
        wire.Status.ShouldBe("NotAccepted");
        wire.Attached.ShouldBeNull();
        wire.ClosedAt.ShouldBeNull();
        wire.EmailDelivery.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-011/BR-9")]
    public void RequesterDetails_OfADeclineAndAnExpiry_AreByteIdentical_ExceptTheirOwnDates()
    {
        // Same dates in both rows: whatever else the JSON holds must not separate a decline from an expiry.
        var declined = Json(ContactRequestViewMapper.Detail(new ContactRequestDetailRow(Row(ContactRequestStatus.Declined, closedAt: _now.AddHours(-2)), []), ContactBox.Sent, _now));
        var expired = Json(ContactRequestViewMapper.Detail(new ContactRequestDetailRow(Row(ContactRequestStatus.Expired, closedAt: _now.AddHours(-2)), []), ContactBox.Sent, _now));

        declined.ShouldBe(expired);
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-2/S6")]
    public void AnUnavailableAttachedCard_IsOnlyItsIdAndAvailableFalse()
    {
        var json = Json(ContactRequestViewMapper.Card(CardRow(_own1, available: false)));

        json.ShouldBe($"{{\"id\":\"{_own1:D}\",\"available\":false}}");
    }

    // ---- answers ----

    [Theory]
    [Trait("AC", "FEAT-011/US-1/S8")]
    [InlineData(true, ContactStatusView.Withdrawn)]
    [InlineData(false, ContactStatusView.NotAccepted)]
    [InlineData(false, ContactStatusView.Accepted)]
    public void Answer_IsReadByWeb(bool changed, ContactStatusView status)
    {
        var wire = Read<ContactAnswer, WireAnswer>(new ContactAnswer(status, changed, null));

        wire.Changed.ShouldBe(changed);
        wire.Status.ShouldBe(status.ToString());
        wire.EmailDelivery.ShouldBeNull();
    }

    [Theory]
    [Trait("AC", "FEAT-011/US-2/S1")]
    [InlineData(EmailDeliveryState.Pending, "Pending")]
    [InlineData(EmailDeliveryState.Sent, "Sent")]
    [InlineData(EmailDeliveryState.Failed, "Failed")]
    public void EmailDelivery_IsTheNameWebExpects(EmailDeliveryState state, string expected)
    {
        Read<ContactAnswer, WireAnswer>(new ContactAnswer(ContactStatusView.Accepted, true, state)).EmailDelivery.ShouldBe(expected);
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-2")]
    public void AcceptAnswer_IsReadByWeb_AsAcceptedChangedWithPendingDelivery()
    {
        var wire = Read<ContactAnswer, WireAnswer>(new ContactAnswer(ContactStatusView.Accepted, true, EmailDeliveryState.Pending));

        (wire.Status, wire.Changed, wire.EmailDelivery).ShouldBe(("Accepted", true, "Pending"));
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-2")]
    public void DeclineAnswer_IsReadByWeb_AndHasNoDeliveryMember()
    {
        var answer = new ContactAnswer(ContactStatusView.Declined, true, null);
        var wire = Read<ContactAnswer, WireAnswer>(answer);

        (wire.Status, wire.Changed, wire.EmailDelivery).ShouldBe(("Declined", true, null));
        Json(answer).ShouldNotContain("emailDelivery");
    }

    [Theory]
    [Trait("AC", "FEAT-011/US-2")]
    [InlineData(ContactStatusView.Accepted, "Accepted")]
    [InlineData(ContactStatusView.Declined, "Declined")]
    [InlineData(ContactStatusView.Expired, "Expired")]
    [InlineData(ContactStatusView.Cancelled, "Cancelled")]
    public void AnAnswerThatChangedNothing_CarriesTheAuthorsCurrentStatusName(ContactStatusView status, string name)
    {
        var wire = Read<ContactAnswer, WireAnswer>(new ContactAnswer(status, false, null));

        (wire.Status, wire.Changed).ShouldBe((name, false));
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-2")]
    public void AcceptedAuthorList_IsReadByWeb_WithTheDeliveryStateOfTheCaller()
    {
        var item = ContactRequestViewMapper.ListItem(Row(ContactRequestStatus.Accepted, closedAt: _now.AddHours(-1)), ContactBox.Received, _now, EmailDeliveryState.Failed);
        var wire = Read<ContactRequestListItem, WireItem>(item);

        (wire.Status, wire.EmailDelivery).ShouldBe(("Accepted", "Failed"));
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-2")]
    public void ADeliveryStateIsNeverShownForARequestThatIsNotAccepted()
    {
        var item = ContactRequestViewMapper.ListItem(Row(ContactRequestStatus.Declined, closedAt: _now.AddHours(-1)), ContactBox.Received, _now, EmailDeliveryState.Pending);

        item.EmailDelivery.ShouldBeNull();
        Json(item).ShouldNotContain("emailDelivery");
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-1")]
    public void Eligibility_CarriesTheDailyLimit_AndWebIgnoresTheUnknownMember()
    {
        var eligibility = new ContactEligibility(ContactEligibilityState.DailyLimit, null, _now, [], 10);

        Json(eligibility).ShouldContain("\"dailyLimit\":10");
        Read<ContactEligibility, WireEligibility>(eligibility).State.ShouldBe("DailyLimit");
    }

    // ---- problems ----

    private static async Task<(string Type, JsonElement? AvailableAgainAt, Dictionary<string, string[]?>? Errors, int Status, string? RetryAfter)> RunAsync(IResult result)
    {
        await using var provider = ApiServices.Build();
        var context = ApiServices.Context(provider);
        await result.ExecuteAsync(context);
        using var body = (await ApiServices.BodyAsync(context)).ShouldNotBeNull();
        var wire = JsonSerializer.Deserialize<WireProblem>(body.RootElement.GetRawText(), _web)!;
        return (wire.Type!, wire.AvailableAgainAt, wire.Errors, context.Response.StatusCode, context.Response.Headers.RetryAfter.ToString());
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-1/S8")]
    public async Task Cooldown409_CarriesAnIsoUtcAvailableAgainAt_WebCanParse()
    {
        var at = new DateTimeOffset(2026, 10, 29, 14, 30, 0, TimeSpan.Zero);

        var problem = await RunAsync(MainProblems.Conflict("contact-cooldown", at));

        problem.Status.ShouldBe(409);
        problem.Type.ShouldEndWith("/contact-cooldown");
        problem.AvailableAgainAt!.Value.GetString().ShouldBe("2026-10-29T14:30:00Z");
        DateTimeOffset.Parse(problem.AvailableAgainAt.Value.GetString()!, System.Globalization.CultureInfo.InvariantCulture).ShouldBe(at);
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-1/S9")]
    public async Task DailyLimit429_CarriesAvailableAgainAt_AndARetryAfterThatAgreesWithIt()
    {
        var at = _now.AddMinutes(90).AddMilliseconds(300);

        var problem = await RunAsync(MainProblems.TooManyRequests("contact-daily-limit", at - _now, at));

        problem.Status.ShouldBe(429);
        problem.Type.ShouldEndWith("/contact-daily-limit");
        var available = DateTimeOffset.Parse(problem.AvailableAgainAt!.Value.GetString()!, System.Globalization.CultureInfo.InvariantCulture);
        available.ShouldBeGreaterThanOrEqualTo(at);
        available.ShouldBeLessThan(at.AddSeconds(1));
        int.Parse(problem.RetryAfter!, System.Globalization.CultureInfo.InvariantCulture).ShouldBe((int)Math.Ceiling((at - _now).TotalSeconds));
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-1/S3")]
    public async Task Validation400_PutsTheFieldCodeWhereWebReadsIt()
    {
        var problem = await RunAsync(MainProblems.Validation(new Dictionary<string, string[]> { ["attachments"] = ["attachments.required"], ["consent"] = ["consent.required"] }));

        problem.Status.ShouldBe(400);
        problem.Errors!["attachments"].ShouldBe(["attachments.required"]);
        problem.Errors["consent"].ShouldBe(["consent.required"]);
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-2/S9")]
    public async Task NotFound404_HasTheStableTypeCode_AndNothingElse()
    {
        var problem = await RunAsync(MainProblems.NotFound("contact-request-not-found"));

        problem.Status.ShouldBe(404);
        problem.Type.ShouldEndWith("/contact-request-not-found");
        problem.AvailableAgainAt.ShouldBeNull();
    }

    // ---- public listing flag ----

    [Fact]
    [Trait("AC", "FEAT-011/US-1/S13")]
    public void ListingDetail_Contactable_IsReadByWeb_AsABool()
    {
        var json = JsonSerializer.Serialize(
            ListingResponseMapper.ToResponse(ListingViews.ForPublic(RowBuilder.Public() with { AuthorContactable = false })),
            JsonForTests.Options);

        JsonSerializer.Deserialize<WireListing>(json, _web)!.Contactable.ShouldBe(false);
    }

    // ---- verbatim copies of the Web wire models (feature/FEAT-011-contact-web, MainWireModels.cs) ----

    private sealed class WireCard
    {
        public Guid Id { get; init; }

        public string? Title { get; init; }

        public string? Type { get; init; }

        public string? Species { get; init; }

        public string? AreaText { get; init; }

        public DateOnly? OccurredOn { get; init; }

        public bool SightingOnly { get; init; }

        public Guid? ThumbnailPhotoId { get; init; }

        public bool Available { get; init; }
    }

    private sealed class WireEligibility
    {
        public string? State { get; init; }

        public DateTimeOffset? OpenRequestSentAt { get; init; }

        public DateTimeOffset? AvailableAgainAt { get; init; }

        public List<WireCard>? EligibleListings { get; init; }
    }

    private sealed record WireCreateBody(Guid ListingId, IReadOnlyList<Guid> AttachedListingIds, bool Consent, int ConsentVersion);

    private sealed class WireCreated
    {
        public Guid Id { get; init; }

        public string? Status { get; init; }

        public DateTimeOffset CreatedAt { get; init; }

        public DateTimeOffset ExpiresAt { get; init; }
    }

    private sealed class WirePage
    {
        public List<WireItem>? Items { get; init; }

        public int Page { get; init; }

        public int PageSize { get; init; }

        public int Total { get; init; }
    }

    private sealed class WireItem
    {
        public Guid Id { get; init; }

        public string? Box { get; init; }

        public string? Status { get; init; }

        public DateTimeOffset CreatedAt { get; init; }

        public DateTimeOffset? ExpiresAt { get; init; }

        public DateTimeOffset? ClosedAt { get; init; }

        public WireCard? Target { get; init; }

        public int? AttachedCount { get; init; }

        public string? EmailDelivery { get; init; }

        public string? Origin { get; init; }
    }

    private sealed class WireSummary
    {
        public int ReceivedOpen { get; init; }
    }

    private sealed class WireDetail
    {
        public Guid Id { get; init; }

        public string? Status { get; init; }

        public DateTimeOffset CreatedAt { get; init; }

        public DateTimeOffset? ExpiresAt { get; init; }

        public DateTimeOffset? ClosedAt { get; init; }

        public WireCard? Target { get; init; }

        public List<WireCard>? Attached { get; init; }

        public string? Box { get; init; }

        public string? EmailDelivery { get; init; }

        public string? Origin { get; init; }

        public bool IsAuthorView => Box is null ? Attached is not null : string.Equals(Box, "received", StringComparison.Ordinal);
    }

    private sealed class WireAnswer
    {
        public string? Status { get; init; }

        public bool Changed { get; init; }

        public string? EmailDelivery { get; init; }
    }

    private sealed class WireProblem
    {
        public string? Type { get; init; }

        public JsonElement? AvailableAgainAt { get; init; }

        public JsonElement? RequestId { get; init; }

        public Dictionary<string, string[]?>? Errors { get; init; }

        public string? TraceId { get; init; }
    }

    private sealed class WireListing
    {
        public bool? Contactable { get; init; }
    }

    private sealed class WireMatchContact
    {
        public string? State { get; init; }

        public DateTimeOffset? ConfirmedAt { get; init; }

        public DateTimeOffset? AvailableAgainAt { get; init; }

        public Guid? ReceivedRequestId { get; init; }
    }

    private sealed class WireMatchCard
    {
        public Guid ListingId { get; init; }

        public string? Kind { get; init; }

        public WireMatchContact? Contact { get; init; }
    }

    private sealed class WireConfirmation
    {
        public string? Status { get; init; }

        public Guid? RequestId { get; init; }

        public DateTimeOffset ConfirmedAt { get; init; }

        public DateTimeOffset? ExpiresAt { get; init; }
    }

    // ---- FEAT-029: the match confirmation and the origin ----

    [Fact]
    [Trait("AC", "FEAT-029/US-2/S1")]
    public void TheOrigin_IsReadByWeb_AndAnOldPayloadWithoutItStillReads()
    {
        var item = ContactRequestViewMapper.ListItem(new ContactRequestRow(_requestId, Guid.NewGuid(), Guid.NewGuid(), ContactRequestStatus.Open, null, _now.AddDays(-1), _now.AddDays(6), null, CardRow(_target), 2, ContactRequestOrigin.MatchConfirmation), ContactBox.Received, _now);
        var detail = ContactRequestViewMapper.Detail(new ContactRequestDetailRow(Row(ContactRequestStatus.Open), [CardRow(_own1)]), ContactBox.Received, _now);

        Read<ContactRequestListItem, WireItem>(item).Origin.ShouldBe("MatchConfirmation");
        Read<ContactRequestDetail, WireDetail>(detail).Origin.ShouldBe("ListingContact");
        JsonSerializer.Deserialize<WireItem>("""{"id":"cccccccc-0000-0000-0000-000000000001","status":"Open","createdAt":"2026-10-27T10:00:00+00:00"}""", _web)!.Origin.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-029/US-1/S1")]
    public void TheMatchCardContact_IsReadByWeb()
    {
        var at = new DateTimeOffset(2026, 10, 12, 9, 0, 0, TimeSpan.Zero);
        var response = new Main.Api.Features.Matches.MatchCardResponse(
            _target, Main.Application.Listings.Matches.MatchKind.Chip, "T", ListingType.Found, Species.Cat, new DateOnly(2026, 10, 14), "A", null, 100, "Under1Km", 1, ["SameMicrochip"],
            new Main.Api.Features.Matches.MatchContactResponse(Main.Application.Listings.Matches.MatchContactState.CoolDown, at, at.AddDays(1), null));

        var wire = Read<Main.Api.Features.Matches.MatchCardResponse, WireMatchCard>(response);

        wire.Contact.ShouldNotBeNull().State.ShouldBe("CoolDown");
        wire.Contact.ConfirmedAt.ShouldBe(at);
        wire.Contact.AvailableAgainAt.ShouldBe(at.AddDays(1));
        wire.Contact.ReceivedRequestId.ShouldBeNull();
        Json(response).ShouldNotContain("receivedRequestId");
    }

    [Fact]
    [Trait("AC", "FEAT-029/US-1/S1")]
    public void ACardWithoutAContactState_LeavesTheMemberOut()
    {
        var response = new Main.Api.Features.Matches.MatchCardResponse(
            _target, Main.Application.Listings.Matches.MatchKind.Chip, "T", ListingType.Found, Species.Cat, new DateOnly(2026, 10, 14), "A", null, 100, "Under1Km", 1, ["SameMicrochip"]);

        Json(response).ShouldNotContain("contact");
        Read<Main.Api.Features.Matches.MatchCardResponse, WireMatchCard>(response).Contact.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-029/US-1/S1")]
    public void TheConfirmationAnswer_IsReadByWeb_ForSentAndForARepeat()
    {
        var sent = Read<Main.Api.Features.Matches.MatchConfirmationResponse, WireConfirmation>(
            new Main.Api.Features.Matches.MatchConfirmationResponse(Main.Application.Listings.Matches.MatchConfirmationStatus.Sent, _requestId, _now, _now.AddDays(7)));
        var repeat = Read<Main.Api.Features.Matches.MatchConfirmationResponse, WireConfirmation>(
            new Main.Api.Features.Matches.MatchConfirmationResponse(Main.Application.Listings.Matches.MatchConfirmationStatus.AlreadyConfirmed, null, _now, null));

        (sent.Status, sent.RequestId, sent.ConfirmedAt, sent.ExpiresAt).ShouldBe(("Sent", _requestId, _now, _now.AddDays(7)));
        (repeat.Status, repeat.RequestId, repeat.ExpiresAt).ShouldBe(("AlreadyConfirmed", null, null));
    }

    [Fact]
    [Trait("AC", "FEAT-029/US-1/S7")]
    public void TheRequestIdOfAReceivedMatch_IsReadByWebFromTheProblem()
    {
        var problem = Main.Api.Hosting.MainProblems.Conflict("match-request-received", requestId: _requestId);

        var wire = JsonSerializer.Deserialize<WireProblem>(JsonSerializer.Serialize(problem.ProblemDetails, JsonForTests.Options), _web)!;

        wire.Type.ShouldEndWith("/match-request-received");
        wire.RequestId.ShouldNotBeNull().GetString().ShouldBe(_requestId.ToString("D"));
    }

    [Fact]
    [Trait("AC", "FEAT-029/US-1/S1")]
    public void TheConfirmRoute_AndTheBodyWebSends_AreTheOnesMainReads()
    {
        Main.Api.Features.Matches.MatchesEndpoints.ConfirmationRoute.ShouldBe("/{id:guid}/matches/{counterpartId:guid}/confirmation");
        Main.Api.Features.Matches.MatchesEndpoints.GroupPrefix.ShouldBe("/api/listings");

        var body = JsonSerializer.Deserialize<Main.Api.Features.Matches.ConfirmMatchBody>("""{"consent":true,"consentVersion":1}""", _web)!;

        body.ShouldBe(new Main.Api.Features.Matches.ConfirmMatchBody(true, 1));
    }
}
