namespace Main.Domain.ContactRequests;

/// <summary>Where a contact request came from. Answer, expiry and cancellation do not branch on it; only the request e-mail and the consent text do (ADR-0040).</summary>
public enum ContactRequestOrigin : byte
{
    /// <summary>The requester asked the author of a listing for contact.</summary>
    ListingContact = 1,

    /// <summary>The requester confirmed a match ("this is my pet", FEAT-029, ADR-0040): the author sees match wording; the consent text has its own version.</summary>
    MatchConfirmation = 2,
}
