namespace Main.Domain.ContactRequests;

/// <summary>
/// The stored state of a contact request (FEAT-011, <c>main.ContactRequests.Status</c>). The numbers are stored and never change.
/// What a person sees is a different vocabulary: the requester never learns whether a request was declined or expired (BR-9).
/// </summary>
public enum ContactRequestStatus : byte
{
    /// <summary>Waiting for the author's answer until <see cref="ContactRequest.ExpiresAt"/>.</summary>
    Open = 1,

    /// <summary>The author agreed: both addresses are mailed.</summary>
    Accepted = 2,

    /// <summary>The author said no.</summary>
    Declined = 3,

    /// <summary>The author did not answer in time.</summary>
    Expired = 4,

    /// <summary>The request ended before an answer; <see cref="ContactRequest.CancelReason"/> says why.</summary>
    Cancelled = 5,
}
