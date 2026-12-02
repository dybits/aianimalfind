namespace Main.Domain.Email;

/// <summary>
/// What an e-mail in the outbox says (FEAT-011, ADR-0023). The numbers are stored in <c>main.EmailOutbox.Kind</c> and never change.
/// Values from 50 up are the match e-mails (FEAT-025, ADR-0037): they are about a match notice, not a contact request.
/// </summary>
public enum EmailKind : byte
{
    /// <summary>To the author: someone wants to share e-mail addresses about a listing. Names the listing and the deadline, never the requester (BR-7).</summary>
    ContactRequested = 1,

    /// <summary>To one of the two parties: the request was accepted; the mail carries the other party's address (the counterpart) and sets it as <c>Reply-To</c>.</summary>
    ContactAccepted = 2,

    /// <summary>To the requester: the request was not accepted (declined, expired or cancelled - the text is the same for all).</summary>
    ContactNotAccepted = 3,

    /// <summary>To the requester when the author's account was erased: the same message without any listing data, because the listing is gone.</summary>
    ContactNotAcceptedNeutral = 4,

    /// <summary>To the author of one of two listings that share a microchip number: a possible match for their own listing (FEAT-025). Always sent while the listing is active.</summary>
    MatchChip = 50,

    /// <summary>To the author of a listing that has a very likely AI match (FEAT-025): at most 3 a day, can be switched off.</summary>
    MatchAi = 51,

    /// <summary>
    /// To the author of Closed listings that the retention rule deletes in about seven days (FEAT-028): one pending e-mail per author, no listing or request ids - the dispatcher
    /// lists the author's listings in the window at send time. Cannot be switched off (a service notice).
    /// </summary>
    ListingRetentionWarning = 60,
}
