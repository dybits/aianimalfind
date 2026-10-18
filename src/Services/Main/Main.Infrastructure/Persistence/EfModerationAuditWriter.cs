using Main.Application.Abstractions;
using Main.Domain.Moderation;
using Microsoft.EntityFrameworkCore;

namespace Main.Infrastructure.Persistence;

/// <summary>
/// Adds audit entries and nothing else: this type deliberately has no method that updates or deletes one (risk R-6). A unit test
/// pins that by reflection.
/// </summary>
internal sealed class EfModerationAuditWriter(MainDbContext db) : IModerationAuditWriter
{
    public void Add(ModerationAction action)
    {
        ArgumentNullException.ThrowIfNull(action);
        db.ModerationActions.Add(action);
    }

    public Task<bool> ExistsAsync(Guid id, CancellationToken cancellationToken) =>
        db.ModerationActions.AsNoTracking().AnyAsync(action => action.Id == id, cancellationToken);
}
