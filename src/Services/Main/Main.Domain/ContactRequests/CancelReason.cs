namespace Main.Domain.ContactRequests;

/// <summary>Why a contact request was cancelled (<c>main.ContactRequests.CancelReason</c>, set exactly when the status is Cancelled). Stored numbers never change.</summary>
public enum CancelReason : byte
{
    /// <summary>The requester withdrew the request (A5).</summary>
    Withdrawn = 1,

    /// <summary>The listing the request asks about left Active (closed, removed or deleted).</summary>
    TargetUnavailable = 2,

    /// <summary>No listing the requester attached is Active any more (BR-16).</summary>
    AttachmentsUnavailable = 3,
}
