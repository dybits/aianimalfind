using System.Linq.Expressions;
using Auth.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Auth.Infrastructure.DeletionConfirmations;

/// <summary>
/// The one statement that makes a stored confirmation due once the erasure is complete (FEAT-012, ADR-0024). It is used by the completion
/// transaction (<c>MarkDoneAsync</c>) and by the start-up repair, so the rule is in one place. It is conditional (<c>ErasureCompletedAt IS NULL</c>),
/// so a repeat after a lost answer changes nothing.
/// </summary>
internal static class DeletionConfirmationCompletion
{
    /// <summary>
    /// The hard stop after completion: the smaller of the existing stop (the request plus the wait for Main) and <paramref name="limit"/> (the
    /// completion time plus the send window). Written as an expression so the same rule is translated to SQL and can be checked at the boundary.
    /// </summary>
    internal static Expression<Func<DeletionConfirmation, DateTimeOffset>> DeleteByAfterCompletion(DateTimeOffset limit) =>
        row => row.DeleteBy < limit ? row.DeleteBy : limit;

    /// <summary>The rows that wait for the erasure of this user (at most one: the primary key is the user id).</summary>
    internal static IQueryable<DeletionConfirmation> Waiting(AuthDbContext db, Guid userId) =>
        db.DeletionConfirmations.Where(row => row.UserId == userId && row.ErasureCompletedAt == null);

    /// <summary>
    /// <c>UPDATE ... SET ErasureCompletedAt = completedAt, NextAttemptAt = now, DeleteBy = MIN(DeleteBy, completedAt + window) WHERE UserId = @id
    /// AND ErasureCompletedAt IS NULL</c>. <paramref name="dueAt"/> is when the mail may be tried (the completion time in the normal path; the
    /// repair uses the current time so a long-completed row is not "due in the past" for the age gauge).
    /// </summary>
    internal static Task<int> CompleteAsync(
        AuthDbContext db,
        Guid userId,
        DateTimeOffset completedAt,
        DateTimeOffset dueAt,
        TimeSpan sendWindow,
        CancellationToken cancellationToken)
    {
        var limit = completedAt + sendWindow;
        return Waiting(db, userId).ExecuteUpdateAsync(
            setters => setters
                .SetProperty(row => row.ErasureCompletedAt, (DateTimeOffset?)completedAt)
                .SetProperty(row => row.NextAttemptAt, (DateTimeOffset?)dueAt)
                .SetProperty(row => row.DeleteBy, DeleteByAfterCompletion(limit)),
            cancellationToken);
    }
}
