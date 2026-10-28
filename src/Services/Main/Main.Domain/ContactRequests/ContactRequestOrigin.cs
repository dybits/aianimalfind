namespace Main.Domain.ContactRequests;

/// <summary>Where a contact request came from. Answer, expiry, cancellation, e-mails and consent do not branch on it (US-3).</summary>
public enum ContactRequestOrigin : byte
{
    /// <summary>The requester asked the author of a listing for contact.</summary>
    ListingContact = 1,

    /// <summary>Reserved for the match confirmation of story 5.2.</summary>
    MatchConfirmation = 2,
}
