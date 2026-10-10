using Auth.Infrastructure.Audit;

namespace Auth.Infrastructure.Roles;

/// <summary>What the first-Admin bootstrap did for one Google sign-in.</summary>
public enum BootstrapDecision
{
    /// <summary>Nothing to do: not configured, another account, or the email is not authoritative. Nothing is logged.</summary>
    NotApplicable,

    /// <summary>The configured owner became Admin (audit 1505).</summary>
    Applied,

    /// <summary>The configured owner signed in but was not made Admin (audit 1506): see <see cref="BootstrapOutcome.IgnoredReason"/>.</summary>
    Ignored,
}

/// <summary>The decision of the bootstrap rule and, when it was ignored, why.</summary>
public sealed record BootstrapOutcome
{
    private BootstrapOutcome(BootstrapDecision decision)
    {
        Decision = decision;
    }

    /// <summary>The decision.</summary>
    public BootstrapDecision Decision { get; }

    /// <summary>Why an <see cref="BootstrapDecision.Ignored"/> bootstrap did not grant Admin.</summary>
    public BootstrapIgnoredReason? IgnoredReason { get; private init; }

    /// <summary>The bootstrap does not apply to this sign-in.</summary>
    public static BootstrapOutcome NotApplicable { get; } = new(BootstrapDecision.NotApplicable);

    /// <summary>The owner was made Admin.</summary>
    public static BootstrapOutcome Applied { get; } = new(BootstrapDecision.Applied);

    /// <summary>The owner signed in; Admin was not granted.</summary>
    public static BootstrapOutcome Ignored(BootstrapIgnoredReason reason) => new(BootstrapDecision.Ignored) { IgnoredReason = reason };
}
