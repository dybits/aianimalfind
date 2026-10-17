namespace Main.Application.Abstractions;

/// <summary>The caller's current staff role, as Auth says it now (ADR-0012).</summary>
public enum StaffRoleCheck
{
    /// <summary>Auth says the caller is a Moderator or an Admin.</summary>
    Staff,

    /// <summary>Auth says the caller is not staff (or no longer knows the token).</summary>
    NotStaff,

    /// <summary>Auth could not be asked (timeout, no connection, 5xx): the answer is unknown.</summary>
    Unavailable,
}

/// <summary>
/// Asks Auth for the caller's current roles with the caller's own bearer token, once per request (ADR-0012 section 2). The token role
/// claim can lag by up to 15 minutes; this closes the gap for staff actions and the staff view.
/// </summary>
public interface ICurrentStaffRoleChecker
{
    /// <summary>The current role of the caller of the running request.</summary>
    Task<StaffRoleCheck> CheckAsync(CancellationToken cancellationToken);
}
