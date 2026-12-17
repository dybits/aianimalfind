namespace Main.Application.Removal;

/// <summary>
/// Why Auth must not remove an unverified account (FEAT-040, ADR-0043). The names are the words of the wire answer, so they are never
/// renamed. <see cref="None"/> is the only value that lets Auth go on.
/// </summary>
public enum RemovalKeepReason
{
    /// <summary>Main holds nothing that protects the account.</summary>
    None = 0,

    /// <summary>The user has at least one listing of any status, soft-deleted ones not yet purged included.</summary>
    Listing = 1,

    /// <summary>The user is the requester or the author of at least one contact request.</summary>
    ContactRequest = 2,

    /// <summary>Main already knows the e-mail address as verified.</summary>
    VerifiedInMain = 3,
}
