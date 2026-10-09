namespace Auth.Infrastructure.Google;

/// <summary>
/// Why a Google sign-in was refused. The category goes to the audit log (event 1404) and the metrics only: the response is
/// always the generic <c>401</c> (or <c>409</c>), never the reason, and the token is never part of it.
/// </summary>
public enum GoogleRejectionReason
{
    /// <summary>Not a well-formed compact JWS (oversized, wrong number of parts, unreadable header or payload, encrypted).</summary>
    Malformed,

    /// <summary>The signature does not verify with a key Google publishes, the algorithm is not RS256, the token is unsigned, or the <c>kid</c> is unknown.</summary>
    InvalidSignature,

    /// <summary>The issuer is not one of Google's two documented issuers.</summary>
    InvalidIssuer,

    /// <summary>The audience is not our client ID (a token issued for another application).</summary>
    InvalidAudience,

    /// <summary>The token has expired.</summary>
    Expired,

    /// <summary>The token was issued longer ago than the maximum token age.</summary>
    TooOld,

    /// <summary>The token claims to be valid or issued in the future (beyond the clock skew).</summary>
    NotYetValid,

    /// <summary>A required claim (<c>sub</c>, <c>email</c>, <c>iat</c>, <c>exp</c>, <c>nonce</c>) is missing or malformed.</summary>
    MissingClaim,

    /// <summary>The nonce of the token is not the hash of the nonce verifier sent with it.</summary>
    NonceMismatch,

    /// <summary>The proof was already redeemed once (replay).</summary>
    Replay,

    /// <summary>Google did not verify the email address.</summary>
    UnverifiedEmail,

    /// <summary>The email belongs to an account that is linked to a different Google account id.</summary>
    SubjectConflict,

    /// <summary>The email matches a password account but is not authoritative for linking (not Gmail, no matching Workspace domain).</summary>
    LinkNotAllowed,

    /// <summary>A concurrent request won the race twice; the client may try again.</summary>
    Conflict,
}
