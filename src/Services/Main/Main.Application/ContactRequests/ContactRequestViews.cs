using System.Text.Json.Serialization;
using Main.Domain.Listings;

namespace Main.Application.ContactRequests;

// The JSON of the contact request API (02-architecture.md sections 3 and 3.1). camelCase names, enums as their names, an optional
// member that is null is left out. None of these types holds an e-mail address, an author id or an exact point: Main never sends one.

/// <summary>Which of a person's two lists: the requests they received (as author) or sent (as requester).</summary>
public enum ContactBox
{
    Received = 1,
    Sent = 2,
}

/// <summary>
/// The status a person sees. The author sees what is stored; the requester sees <see cref="NotAccepted"/> for declined, expired and
/// every cancelled request except their own withdrawal, so a decline cannot be told from an expiry (A6, BR-9).
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ContactStatusView
{
    Open,
    Accepted,
    Declined,
    Expired,
    Cancelled,
    NotAccepted,
    Withdrawn,
}

/// <summary>Where a request came from, as the lists and the detail show it (FEAT-029): the Web labels a match confirmation "Match".</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ContactOriginView
{
    ListingContact,
    MatchConfirmation,
}

/// <summary>Whether the e-mail with the other person's address has been sent (accepted requests only, per caller).</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum EmailDeliveryState
{
    Pending,
    Sent,
    Failed,
}

/// <summary>What a person may do about a listing's author (the button state of the listing page).</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ContactEligibilityState
{
    Available,
    OwnListing,
    NotContactable,
    NoEligibleListing,
    RequestOpen,
    CoolDown,
    AlreadyShared,
    DailyLimit,

    /// <summary>The caller's own e-mail address is not verified (FEAT-013). Appended last so existing consumers keep their values.</summary>
    EmailNotVerified,
}

/// <summary>
/// The public fields of a listing inside a contact request (<c>ListingCard</c>): no author, no exact point, no chip, no description. A
/// listing that is not Active (or is deleted) is only its id and <c>available = false</c>.
/// </summary>
public sealed record ContactCardView(
    Guid Id,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Title,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ListingType? Type,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Species? Species,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? AreaText,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateOnly? OccurredOn,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? SightingOnly,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? ThumbnailPhotoId,
    bool Available);

/// <summary>One row of a list. <c>ClosedAt</c> is only ever set in the author's box; <c>AttachedCount</c> only there too.</summary>
public sealed record ContactRequestListItem(
    Guid Id,
    string Box,
    ContactStatusView Status,
    DateTimeOffset CreatedAt,
    DateTimeOffset ExpiresAt,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateTimeOffset? ClosedAt,
    ContactCardView Target,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? AttachedCount,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] EmailDeliveryState? EmailDelivery,
    ContactOriginView Origin = ContactOriginView.ListingContact);

/// <summary>A page of a list: <c>{ items, page, pageSize, total }</c>.</summary>
public sealed record ContactRequestPage(IReadOnlyList<ContactRequestListItem> Items, int Page, int PageSize, int Total);

/// <summary>
/// The detail of a request. The author's view (<c>box = "received"</c>) always has <c>attached</c> (possibly empty) and the closing time;
/// the requester's view (<c>box = "sent"</c>) has neither, because a closing time before the expiry would separate a decline from an expiry.
/// </summary>
public sealed record ContactRequestDetail(
    Guid Id,
    string Box,
    ContactStatusView Status,
    DateTimeOffset CreatedAt,
    DateTimeOffset ExpiresAt,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateTimeOffset? ClosedAt,
    ContactCardView Target,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<ContactCardView>? Attached,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] EmailDeliveryState? EmailDelivery,
    ContactOriginView Origin = ContactOriginView.ListingContact);

/// <summary><c>GET /api/my/contact-requests/summary</c>: how many open requests wait for the person's answer.</summary>
public sealed record ContactSummary(int ReceivedOpen);

/// <summary>The 201 answer of a sent request.</summary>
public sealed record ContactRequestCreated(Guid Id, ContactStatusView Status, DateTimeOffset CreatedAt, DateTimeOffset ExpiresAt);

/// <summary>The 200 answer of withdraw (and later accept and decline). <c>Changed = false</c> means the request had ended already; the status is then the current one.</summary>
public sealed record ContactAnswer(
    ContactStatusView Status,
    bool Changed,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] EmailDeliveryState? EmailDelivery);

/// <summary><c>GET /api/listings/{id}/contact-eligibility</c>: the state, its times, the caller's own Active listings that could be attached and the daily limit (<c>ContactRequests:DailyLimit</c>, so a client can word the limit text without a constant; QA D2).</summary>
public sealed record ContactEligibility(
    ContactEligibilityState State,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateTimeOffset? OpenRequestSentAt,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateTimeOffset? AvailableAgainAt,
    IReadOnlyList<ContactCardView> EligibleListings,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? DailyLimit = null);
