using AIAnimalFind.Migrator.Model;

namespace AIAnimalFind.Migrator.Planning;

/// <summary>Proof that a person approved the schema gate of this run (the succeeded approval checkpoint of stage SchemaApproval in the run timeline).</summary>
internal interface IApprovalEvidence
{
    /// <summary>True when this run's timeline holds a succeeded approval of stage <c>SchemaApproval</c>.</summary>
    Task<bool> HasApprovalAsync(CancellationToken cancellationToken);
}

/// <summary>The decision of <see cref="ApprovalEnforcer"/>. <see cref="Message"/> is set when apply must stop before any write.</summary>
internal sealed record ApprovalDecision(bool Allowed, string? Message)
{
    public static ApprovalDecision Allow { get; } = new(true, null);
}

/// <summary>
/// The gate of step 0 (US-4). Runs before any write: every destructive migration that is pending right now must have been in the plan the approver
/// saw, the stage graph must have passed <c>--approved True</c>, and the run timeline must show the approval. Expand-only runs need nothing.
/// </summary>
internal static class ApprovalEnforcer
{
    public static async Task<ApprovalDecision> EnforceAsync(
        IReadOnlyList<DatabasePlan> current,
        SchemaPlan approvedPlan,
        bool approved,
        IApprovalEvidence evidence,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(approvedPlan);
        ArgumentNullException.ThrowIfNull(evidence);

        var destructive = current
            .SelectMany(d => d.PendingDestructive.Select(m => (d.Database, Migration: m)))
            .ToList();
        if (destructive.Count == 0)
        {
            return ApprovalDecision.Allow;
        }

        var planned = approvedPlan.Databases
            .SelectMany(d => d.PendingDestructive.Select(m => (d.Database, m.Id)))
            .ToHashSet();

        // Report the first offender in database order; the message names database and migration only (never SQL text).
        foreach (var (database, migration) in destructive)
        {
            if (!planned.Contains((database, migration.Id)) || !approved)
            {
                return Refuse(database, migration.Id);
            }
        }

        var found = await evidence.HasApprovalAsync(cancellationToken).ConfigureAwait(false);
        return found ? ApprovalDecision.Allow : Refuse(destructive[0].Database, destructive[0].Migration.Id);
    }

    private static ApprovalDecision Refuse(string database, string migrationId) =>
        new(false, $"destructive migration {database}/{migrationId} is not approved in this run; nothing was applied");
}
