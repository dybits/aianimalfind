using Auth.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Auth.Infrastructure.DeletionConfirmations;

/// <summary>
/// EF Core implementation of <see cref="IDeletionConfirmationStore"/>. The SQL (filtered indexes, conditional updates) is verified by the manual
/// session; the shape of the queries is pinned without a database.
/// </summary>
internal sealed class EfDeletionConfirmationStore(AuthDbContext db, IOptions<DeletionConfirmationOptions> options) : IDeletionConfirmationStore
{
    public async Task<int> RepairCompletedAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        var repaired = 0;
        foreach (var completed in await CompletedButNotDue().ToListAsync(cancellationToken))
        {
            repaired += await DeletionConfirmationCompletion.CompleteAsync(
                db, completed.UserId, completed.MainErasedAt, now, options.Value.SendWindow, cancellationToken);
        }

        return repaired;
    }

    /// <summary>Confirmations that wait for the erasure although Main confirmed it: a join on the erasure row with <c>MainErasedAt IS NOT NULL</c>.</summary>
    internal IQueryable<CompletedErasure> CompletedButNotDue() =>
        db.DeletionConfirmations
            .AsNoTracking()
            .Where(row => row.ErasureCompletedAt == null)
            .Join(
                db.UserErasures.Where(erasure => erasure.MainErasedAt != null),
                row => row.UserId,
                erasure => erasure.UserId,
                (row, erasure) => new CompletedErasure(row.UserId, erasure.MainErasedAt!.Value));
}

/// <summary>A confirmation whose erasure was confirmed by Main at <paramref name="MainErasedAt"/>.</summary>
internal sealed record CompletedErasure(Guid UserId, DateTimeOffset MainErasedAt);
