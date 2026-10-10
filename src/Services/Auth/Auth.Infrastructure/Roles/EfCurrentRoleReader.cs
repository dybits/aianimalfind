using Auth.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Auth.Infrastructure.Roles;

/// <summary>EF Core implementation: one read-only query over the user-role link table and the roles.</summary>
internal sealed class EfCurrentRoleReader(AuthDbContext db) : ICurrentRoleReader
{
    public async Task<IReadOnlyList<string>> GetRolesAsync(Guid userId, CancellationToken cancellationToken) =>
        await db.UserRoles
            .AsNoTracking()
            .Where(link => link.UserId == userId)
            .Join(db.Roles, link => link.RoleId, role => role.Id, (_, role) => role.Name!)
            .ToListAsync(cancellationToken);
}
