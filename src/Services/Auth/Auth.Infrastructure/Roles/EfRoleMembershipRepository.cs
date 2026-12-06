using System.Data;
using Auth.Infrastructure.Accounts;
using Auth.Infrastructure.Identity;
using Auth.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Auth.Infrastructure.Roles;

/// <summary>
/// EF Core implementation of <see cref="IRoleMembershipRepository"/>. The SQL is verified by the manual checks (the application
/// lock, the revoke, the last-Admin 409); the shape of the read queries is pinned by tests that translate them without a database.
/// </summary>
internal sealed class EfRoleMembershipRepository(AuthDbContext db) : IRoleMembershipRepository
{
    /// <summary>
    /// Constant SQL, no user input: an exclusive application lock owned by the current transaction, 5 s wait. The return code of
    /// <c>sp_getapplock</c> (0 and 1 = granted, negative = timeout, cancelled, deadlock victim or error) comes back in <c>@result</c>.
    /// </summary>
    internal const string LockSql =
        "EXEC @result = sp_getapplock @Resource = N'auth.role-membership', @LockMode = N'Exclusive', @LockOwner = N'Transaction', @LockTimeout = 5000;";

    public async Task<bool> AcquireRoleLockAsync(CancellationToken cancellationToken)
    {
        if (db.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException("The role lock is owned by a transaction; none is open.");
        }

        var result = new SqlParameter("@result", SqlDbType.Int) { Direction = ParameterDirection.Output };
        await db.Database.ExecuteSqlRawAsync(LockSql, [result], cancellationToken);

        return result.Value is int code && code >= 0;
    }

    public Task<RoleMember?> FindMemberAsync(Guid userId, CancellationToken cancellationToken) =>
        db.Users
            .AsNoTracking()
            .Where(user => user.Id == userId)
            .Select(user => new RoleMember(user.Id, user.Email))
            .FirstOrDefaultAsync(cancellationToken);

    public async Task<IReadOnlyList<string>> GetRolesAsync(Guid userId, CancellationToken cancellationToken) =>
        await RoleNamesOf(userId).ToListAsync(cancellationToken);

    public Task<int> CountUsersInRoleAsync(string role, CancellationToken cancellationToken) =>
        MembersOf(role).CountAsync(cancellationToken);

    public async Task<StaffEligibility> GetStaffEligibilityAsync(Guid userId, CancellationToken cancellationToken)
    {
        var facts = await EligibilityFacts(userId).FirstOrDefaultAsync(cancellationToken);
        return facts is null
            ? StaffEligibility.EmailNotVerified
            : StaffEligibilityRule.Evaluate(facts.EmailConfirmed, facts.HasGoogleLogin, facts.GoogleEmailAuthoritative);
    }

    public async Task AddToRoleAsync(Guid userId, string role, CancellationToken cancellationToken)
    {
        var roleId = await RoleIdAsync(role, cancellationToken);
        db.UserRoles.Add(new IdentityUserRole<Guid> { UserId = userId, RoleId = roleId });
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task RemoveFromRoleAsync(Guid userId, string role, CancellationToken cancellationToken)
    {
        var roleId = await RoleIdAsync(role, cancellationToken);
        await db.UserRoles
            .Where(link => link.UserId == userId && link.RoleId == roleId)
            .ExecuteDeleteAsync(cancellationToken);
    }

    public Task UpdateSecurityStampAsync(Guid userId, CancellationToken cancellationToken)
    {
        var securityStamp = Guid.NewGuid().ToString();
        var concurrencyStamp = Guid.NewGuid().ToString();

        // Both stamps change: sessions bound to the old security stamp die at their next rotation, and an Identity update that
        // loaded the account before this change fails its concurrency check instead of silently undoing it.
        return db.Users
            .Where(user => user.Id == userId)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(user => user.SecurityStamp, securityStamp)
                    .SetProperty(user => user.ConcurrencyStamp, concurrencyStamp),
                cancellationToken);
    }

    /// <summary>The names of the roles of one account.</summary>
    internal IQueryable<string> RoleNamesOf(Guid userId) =>
        db.UserRoles
            .AsNoTracking()
            .Where(link => link.UserId == userId)
            .Join(db.Roles, link => link.RoleId, role => role.Id, (_, role) => role.Name!);

    /// <summary>The ids of the accounts that hold one role.</summary>
    internal IQueryable<Guid> MembersOf(string role) =>
        db.UserRoles
            .AsNoTracking()
            .Join(db.Roles.Where(candidate => candidate.Name == role), link => link.RoleId, candidate => candidate.Id, (link, _) => link.UserId);

    /// <summary>The three facts of the staff-eligibility rule for one account (zero or one row).</summary>
    internal IQueryable<EligibilityRow> EligibilityFacts(Guid userId) =>
        db.Users
            .AsNoTracking()
            .Where(user => user.Id == userId)
            .Select(user => new EligibilityRow(
                user.EmailConfirmed,
                user.GoogleEmailAuthoritative,
                db.UserLogins.Any(login => login.UserId == user.Id && login.LoginProvider == GoogleAccountService.LoginProvider)));

    /// <summary>The columns the staff-eligibility rule reads.</summary>
    internal sealed record EligibilityRow(bool EmailConfirmed, bool GoogleEmailAuthoritative, bool HasGoogleLogin);

    private async Task<Guid> RoleIdAsync(string role, CancellationToken cancellationToken) =>
        await db.Roles
            .AsNoTracking()
            .Where(candidate => candidate.Name == role)
            .Select(candidate => candidate.Id)
            .SingleAsync(cancellationToken);
}
