namespace Main.Domain.Email;

/// <summary>
/// What an e-mail in the outbox says (FEAT-011, ADR-0023). The numbers are stored in <c>main.EmailOutbox.Kind</c> and never change.
/// Values from 50 up are reserved for later features (match e-mails, story 5.1).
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
}
