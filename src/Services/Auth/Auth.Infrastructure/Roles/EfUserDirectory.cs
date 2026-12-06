using Auth.Infrastructure.Accounts;
using Auth.Infrastructure.Identity;
using Auth.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Auth.Infrastructure.Roles;

/// <summary>
/// EF Core implementation of the user directory: <c>AsNoTracking</c>, a projection of the listed columns only, an email prefix
/// match on the unique <c>NormalizedEmail</c> index (EF escapes <c>%</c>, <c>_</c> and <c>[</c> in the term), the role filter through
/// the user-role link table, and a page of at most 50 users plus their roles in one more query.
/// </summary>
internal sealed class EfUserDirectory(AuthDbContext db, ILookupNormalizer normalizer) : IUserDirectory
{
    public async Task<UserDirectoryPage> SearchAsync(UserDirectoryQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        var matching = Matching(query);
        var total = await matching.CountAsync(cancellationToken);
        if (total == 0)
        {
            return new UserDirectoryPage([], 0);
        }

        var rows = await PageOf(matching, query).ToListAsync(cancellationToken);
        var ids = rows.Select(row => row.Id).ToList();
        var links = await db.UserRoles
            .AsNoTracking()
            .Where(link => ids.Contains(link.UserId))
            .Join(db.Roles, link => link.RoleId, role => role.Id, (link, role) => new { link.UserId, Name = role.Name! })
            .ToListAsync(cancellationToken);

        var rolesByUser = links.ToLookup(link => link.UserId, link => link.Name);
        var items = rows
            .Select(row => new UserDirectoryItem(
                row.Id,
                row.Email,
                RoleNames.InCanonicalOrder(rolesByUser[row.Id]),
                StaffEligibilityRule.Evaluate(row.EmailConfirmed, row.HasGoogleLogin, row.GoogleEmailAuthoritative),
                row.HasPassword,
                row.HasGoogleLogin,
                row.CreatedAt))
            .ToList();

        return new UserDirectoryPage(items, total);
    }

    /// <summary>The users that match the filters (no paging).</summary>
    internal IQueryable<AppUser> Matching(UserDirectoryQuery query)
    {
        var users = db.Users.AsNoTracking();

        if (!string.IsNullOrEmpty(query.EmailPrefix))
        {
            // NormalizedEmail is the upper-cased email (Identity's lookup normaliser); StartsWith becomes a LIKE with the term escaped.
            var prefix = normalizer.NormalizeEmail(query.EmailPrefix)!;
            users = users.Where(user => user.NormalizedEmail!.StartsWith(prefix));
        }

        if (!string.IsNullOrEmpty(query.Role))
        {
            var role = query.Role;
            users = users.Where(user => db.UserRoles.Any(link => link.UserId == user.Id && db.Roles.Any(candidate => candidate.Id == link.RoleId && candidate.Name == role)));
        }

        return users;
    }

    /// <summary>One page: ordered by email and then id (a stable order), projected to the listed columns.</summary>
    internal IQueryable<Row> PageOf(IQueryable<AppUser> users, UserDirectoryQuery query) =>
        users
            .OrderBy(user => user.NormalizedEmail)
            .ThenBy(user => user.Id)
            .Skip((query.Page - 1) * query.PageSize)
            .Take(query.PageSize)
            .Select(user => new Row(
                user.Id,
                user.Email ?? string.Empty,
                user.EmailConfirmed,
                user.GoogleEmailAuthoritative,
                user.PasswordHash != null,
                db.UserLogins.Any(login => login.UserId == user.Id && login.LoginProvider == GoogleAccountService.LoginProvider),
                user.CreatedAt));

    /// <summary>The columns read for a listed user. No hash, stamp, lockout or token column is among them.</summary>
    internal sealed record Row(Guid Id, string Email, bool EmailConfirmed, bool GoogleEmailAuthoritative, bool HasPassword, bool HasGoogleLogin, DateTimeOffset CreatedAt);
}
