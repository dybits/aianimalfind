using Microsoft.AspNetCore.Identity;

namespace Auth.Infrastructure.Identity;

/// <summary>
/// An account of the platform. Identity bookkeeping plus the registration time; no phone number, name or
/// address is stored (data minimisation, BR-9). The primary key is an EF Core sequential GUID.
/// </summary>
public class AppUser : IdentityUser<Guid>
{
    /// <summary>When the account was created (UTC).</summary>
    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>
    /// True when the account's Google login was created, linked or last confirmed with an <b>authoritative</b> email: Google vouched
    /// for the stored address itself (a plain ASCII <c>@gmail.com</c> / <c>@googlemail.com</c> address or one in the Workspace domain
    /// <c>hd</c>), the same rule as account linking and the first-Admin bootstrap (DQ1). The staff roles Moderator and Admin can be
    /// granted only to such accounts (D3, SEC-F3-02): a verified but non-authoritative address (a stale address of a long-gone
    /// mailbox) is not proof of who holds the account today. <see langword="false"/> for every account without a Google login and,
    /// until its next Google sign-in, for every account that existed before this flag.
    /// </summary>
    public bool GoogleEmailAuthoritative { get; set; }

    /// <summary>
    /// FEAT-040, ADR-0043: the moment from which a password account whose e-mail address is never verified may be removed. Stored per
    /// account, never computed from a setting later, and never moved earlier by any code. <see langword="null"/> means "never removed".
    /// Set at registration (<c>CreatedAt + Period</c>) or by the first run of the removal worker for an account that had none.
    /// </summary>
    public DateTimeOffset? RemovalDueAt { get; set; }

    /// <summary>
    /// FEAT-040: Main holds a listing or a contact request of this account, so the removal rule never applies to it. Set by the system for
    /// good; no moment is kept for such an account.
    /// </summary>
    public bool RemovalKept { get; set; }
}
