using Main.Application.Email;
using Main.Domain.ContactRequests;
using Main.Domain.Email;

namespace Main.Application.ContactRequests;

/// <summary>
/// Stores the expiry of an Open request whose time has come and queues the "not accepted" e-mail to the requester (BR-5, BR-7). Used by
/// every write that meets such a request before the expiry worker did, inside the caller's transaction. The e-mail is queued exactly when
/// the request changed, so it cannot be sent twice (the de-duplication index is the second guard).
/// </summary>
internal static class ContactRequestExpiry
{
    /// <summary>Returns <see langword="true"/> when the request was stored as Expired by this call.</summary>
    public static bool MaterialiseIfDue(ContactRequest request, DateTimeOffset now, IEmailOutboxWriter outbox)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(outbox);

        if (!request.Expire(now))
        {
            return false;
        }

        outbox.Queue(EmailKind.ContactNotAccepted, request.RequesterId, null, request.Id, now);
        return true;
    }

    /// <summary>The pair entry the repeat rules read, taken from a tracked request.</summary>
    public static PairEntry Entry(ContactRequest request) =>
        new(request.Status, request.CreatedAt, request.ExpiresAt, request.ClosedAt);
}
