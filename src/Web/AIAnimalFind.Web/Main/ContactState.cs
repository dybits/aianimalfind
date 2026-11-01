namespace AIAnimalFind.Web.Main;

/// <summary>What a signed-in person may do about a listing (<c>state</c> of the contact eligibility answer of Main).</summary>
internal enum ContactState
{
    /// <summary>A name Web does not know: the page says contact is unavailable and offers nothing.</summary>
    Unknown,

    /// <summary>The person can send a request.</summary>
    Available,

    /// <summary>The person is the author.</summary>
    OwnListing,

    /// <summary>Not Active, deleted, unknown, imported (no author) or the author's account is gone.</summary>
    NotContactable,

    /// <summary>The person has no Active listing of their own to attach (BR-14).</summary>
    NoEligibleListing,

    /// <summary>A request of this person for this listing is open (BR-3).</summary>
    RequestOpen,

    /// <summary>A request ended without being accepted less than 24 hours ago (A3).</summary>
    CoolDown,

    /// <summary>A request for this listing was accepted: the e-mails were exchanged already.</summary>
    AlreadyShared,

    /// <summary>The person sent the most requests allowed in 24 hours (BR-4).</summary>
    DailyLimit,

    /// <summary>The person's own e-mail address is not verified, so neither sending nor accepting is possible yet (FEAT-013).</summary>
    EmailNotVerified,
}

internal static class ContactStates
{
    /// <summary>Reads the state name of Main; any other value is <see cref="ContactState.Unknown"/>.</summary>
    public static ContactState Parse(string? name) => name switch
    {
        "Available" => ContactState.Available,
        "OwnListing" => ContactState.OwnListing,
        "NotContactable" => ContactState.NotContactable,
        "NoEligibleListing" => ContactState.NoEligibleListing,
        "RequestOpen" => ContactState.RequestOpen,
        "CoolDown" => ContactState.CoolDown,
        "AlreadyShared" => ContactState.AlreadyShared,
        "DailyLimit" => ContactState.DailyLimit,
        "EmailNotVerified" => ContactState.EmailNotVerified,
        _ => ContactState.Unknown,
    };
}
