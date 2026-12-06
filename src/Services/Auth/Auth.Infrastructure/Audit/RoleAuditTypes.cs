namespace Auth.Infrastructure.Audit;

/// <summary>The role management operation an audit entry or metric is about.</summary>
public enum RoleOperation
{
    /// <summary>Granting Moderator or Admin.</summary>
    Grant,

    /// <summary>Revoking Moderator or Admin.</summary>
    Revoke,

    /// <summary>The admin user lookup.</summary>
    Lookup,
}

/// <summary>Why a role change was refused (audit 1503). The response text never depends on more than the status.</summary>
public enum RoleRefusalReason
{
    /// <summary>The revoke would remove the last Admin.</summary>
    LastAdmin,

    /// <summary>The target's email is not proven (ADR-0041): not verified, or a Google email Google does not vouch for. The audit entry names which.</summary>
    NotEligible,

    /// <summary>The role name is not exactly Moderator or Admin (the invalid text is never logged).</summary>
    InvalidRole,

    /// <summary>The role lock timed out (another role change was in progress).</summary>
    LockTimeout,
}

/// <summary>Why the first-Admin bootstrap did not grant Admin although every other condition held (audit 1506).</summary>
public enum BootstrapIgnoredReason
{
    /// <summary>An Admin already exists.</summary>
    AdminExists,

    /// <summary>The role lock timed out; the sign-in went on without Admin and the owner can sign in again.</summary>
    LockTimeout,
}

/// <summary>Which filters an admin user lookup used (audit 1507). The result list itself is never audited.</summary>
public enum UserLookupFilter
{
    /// <summary>No filter: all users, paged.</summary>
    None,

    /// <summary>Email prefix only.</summary>
    Email,

    /// <summary>Role only.</summary>
    Role,

    /// <summary>Email prefix and role.</summary>
    EmailAndRole,
}
