namespace Auth.Infrastructure.Roles;

/// <summary>What a grant or a revoke of a role decided (design section 2.5).</summary>
public enum RoleChangeOutcome
{
    /// <summary>The role was granted or revoked and the transaction committed.</summary>
    Applied,

    /// <summary>Nothing to do: the user already holds the role (grant) or does not hold it (revoke). Nothing was written.</summary>
    NoOp,

    /// <summary>The caller no longer holds Admin (re-checked under the lock). Nothing changed.</summary>
    Forbidden,

    /// <summary>The target account does not exist. Nothing changed.</summary>
    NotFound,

    /// <summary>The revoke would remove the last Admin. Nothing changed.</summary>
    LastAdmin,

    /// <summary>The target account's email is not proven (ADR-0041: not verified, or a non-authoritative Google email). Nothing changed.</summary>
    NotEligible,

    /// <summary>Another role change held the application lock for more than 5 seconds. Nothing changed; try again.</summary>
    LockTimeout,
}

/// <summary>The result of a grant or revoke.</summary>
public sealed record RoleChangeResult
{
    private RoleChangeResult(RoleChangeOutcome outcome)
    {
        Outcome = outcome;
    }

    /// <summary>The decision.</summary>
    public RoleChangeOutcome Outcome { get; }

    /// <summary>The roles of the target after the call (<see cref="RoleChangeOutcome.Applied"/> and <see cref="RoleChangeOutcome.NoOp"/>), else empty.</summary>
    public IReadOnlyList<string> Roles { get; private init; } = [];

    /// <summary>The stored email of the target, for the masked audit entry (null when the target is unknown).</summary>
    public string? TargetEmail { get; private init; }

    /// <summary>Why a grant was refused as <see cref="RoleChangeOutcome.NotEligible"/>; <see langword="null"/> for every other outcome.</summary>
    public StaffEligibility? Eligibility { get; private init; }

    /// <summary>How many refresh sessions the revoke ended (only for an applied revoke).</summary>
    public int SessionsRevoked { get; private init; }

    /// <summary>Whether the call changed the role set.</summary>
    public bool Changed => Outcome == RoleChangeOutcome.Applied;

    /// <summary>The call changed the role set.</summary>
    public static RoleChangeResult Applied(string? targetEmail, int sessionsRevoked = 0) =>
        new(RoleChangeOutcome.Applied) { TargetEmail = targetEmail, SessionsRevoked = sessionsRevoked };

    /// <summary>The role was already in the wanted state.</summary>
    public static RoleChangeResult NoOp(string? targetEmail) => new(RoleChangeOutcome.NoOp) { TargetEmail = targetEmail };

    /// <summary>The caller lost Admin.</summary>
    public static RoleChangeResult Forbidden() => new(RoleChangeOutcome.Forbidden);

    /// <summary>The target does not exist.</summary>
    public static RoleChangeResult NotFound() => new(RoleChangeOutcome.NotFound);

    /// <summary>The last Admin would be removed.</summary>
    public static RoleChangeResult LastAdmin(string? targetEmail) => new(RoleChangeOutcome.LastAdmin) { TargetEmail = targetEmail };

    /// <summary>The target is not eligible for a staff role.</summary>
    public static RoleChangeResult NotEligible(string? targetEmail, StaffEligibility eligibility) =>
        new(RoleChangeOutcome.NotEligible) { TargetEmail = targetEmail, Eligibility = eligibility };

    /// <summary>The role lock timed out.</summary>
    public static RoleChangeResult LockTimeout() => new(RoleChangeOutcome.LockTimeout);

    /// <summary>The same result with the roles the target holds after the call.</summary>
    public RoleChangeResult WithRoles(IReadOnlyList<string> roles) => this with { Roles = roles };
}
