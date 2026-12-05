using Main.Domain.ContactRequests;

namespace Main.Application.ContactRequests;

/// <summary>
/// Turns rows into what a person may see (A6, BR-9, §3.1 of the architecture). This is the one place that decides the vocabulary per
/// viewer: the requester is never given the stored status, a closing time, the author or any address; the author gets the stored values.
/// A request still stored as Open past its expiry is shown as Expired (BR-5).
/// </summary>
public static class ContactRequestViewMapper
{
    /// <summary>The word of <see cref="ContactBox.Received"/> in the JSON.</summary>
    public const string ReceivedBox = "received";

    /// <summary>The word of <see cref="ContactBox.Sent"/> in the JSON.</summary>
    public const string SentBox = "sent";

    public static string BoxName(ContactBox box) => box == ContactBox.Received ? ReceivedBox : SentBox;

    /// <summary>The card of a listing: public fields only, and just the id when the listing is not available.</summary>
    public static ContactCardView Card(ContactCardRow row)
    {
        ArgumentNullException.ThrowIfNull(row);

        return row.Available
            ? new ContactCardView(row.Id, row.Title, row.Type, row.Species, row.AreaText, row.OccurredOn, row.SightingOnly, row.ThumbnailPhotoId, Available: true)
            : new ContactCardView(row.Id, null, null, null, null, null, null, null, Available: false);
    }

    /// <summary>The stored status, with an overdue Open request shown as Expired.</summary>
    public static ContactRequestStatus Effective(ContactRequestStatus stored, DateTimeOffset expiresAt, DateTimeOffset now) =>
        stored == ContactRequestStatus.Open && now >= expiresAt ? ContactRequestStatus.Expired : stored;

    /// <summary>The requester's word: Open, Accepted, Withdrawn (their own withdrawal), and Not accepted for everything else that ended.</summary>
    public static ContactStatusView RequesterStatus(ContactRequestStatus effective, CancelReason? cancelReason) => effective switch
    {
        ContactRequestStatus.Open => ContactStatusView.Open,
        ContactRequestStatus.Accepted => ContactStatusView.Accepted,
        ContactRequestStatus.Cancelled when cancelReason == CancelReason.Withdrawn => ContactStatusView.Withdrawn,
        _ => ContactStatusView.NotAccepted,
    };

    /// <summary>The author's word: what is stored.</summary>
    public static ContactStatusView AuthorStatus(ContactRequestStatus effective) => effective switch
    {
        ContactRequestStatus.Open => ContactStatusView.Open,
        ContactRequestStatus.Accepted => ContactStatusView.Accepted,
        ContactRequestStatus.Declined => ContactStatusView.Declined,
        ContactRequestStatus.Expired => ContactStatusView.Expired,
        _ => ContactStatusView.Cancelled,
    };

    /// <summary>The status a person sees, by the box they look at.</summary>
    public static ContactStatusView StatusFor(ContactBox box, ContactRequestRow row, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(row);

        var effective = Effective(row.Status, row.ExpiresAt, now);
        return box == ContactBox.Received ? AuthorStatus(effective) : RequesterStatus(effective, row.CancelReason);
    }

    /// <summary>The origin of a request as the JSON names it.</summary>
    public static ContactOriginView OriginView(ContactRequestOrigin origin) =>
        origin == ContactRequestOrigin.MatchConfirmation ? ContactOriginView.MatchConfirmation : ContactOriginView.ListingContact;

    /// <summary>The closing time for the author: the stored one, or the expiry time of an overdue request; <see langword="null"/> while Open. Never used for the requester.</summary>
    public static DateTimeOffset? AuthorClosedAt(ContactRequestRow row, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(row);

        return row.ClosedAt ?? (now >= row.ExpiresAt && row.Status == ContactRequestStatus.Open ? row.ExpiresAt : null);
    }

    public static ContactRequestListItem ListItem(ContactRequestRow row, ContactBox box, DateTimeOffset now, EmailDeliveryState? emailDelivery = null)
    {
        ArgumentNullException.ThrowIfNull(row);

        var received = box == ContactBox.Received;
        return new ContactRequestListItem(
            row.Id,
            BoxName(box),
            StatusFor(box, row, now),
            row.CreatedAt,
            row.ExpiresAt,
            received ? AuthorClosedAt(row, now) : null,
            Card(row.Target),
            received ? row.AttachedCount : null,
            AcceptedOnly(emailDelivery, StatusFor(box, row, now)),
            OriginView(row.Origin));
    }

    public static ContactRequestDetail Detail(ContactRequestDetailRow row, ContactBox box, DateTimeOffset now, EmailDeliveryState? emailDelivery = null)
    {
        ArgumentNullException.ThrowIfNull(row);

        var request = row.Request;
        var received = box == ContactBox.Received;
        return new ContactRequestDetail(
            request.Id,
            BoxName(box),
            StatusFor(box, request, now),
            request.CreatedAt,
            request.ExpiresAt,
            received ? AuthorClosedAt(request, now) : null,
            Card(request.Target),
            received ? [.. row.Attached.Select(Card)] : null,
            AcceptedOnly(emailDelivery, StatusFor(box, request, now)),
            OriginView(request.Origin));
    }

    /// <summary>The delivery state is only ever part of an Accepted request (§3.1 item 7).</summary>
    private static EmailDeliveryState? AcceptedOnly(EmailDeliveryState? state, ContactStatusView status) =>
        status == ContactStatusView.Accepted ? state : null;

    /// <summary>The state of one request from the answer of <see cref="IContactRequestQueries.GetEmailDeliveryAsync"/> (<see langword="null"/> when none was asked for).</summary>
    public static EmailDeliveryState? DeliveryOf(IReadOnlyDictionary<Guid, EmailDeliveryState>? delivery, Guid requestId) =>
        delivery is not null && delivery.TryGetValue(requestId, out var state) ? state : null;
}
