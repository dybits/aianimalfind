using Auth.Infrastructure.Accounts;
using Auth.Infrastructure.Identity;
using Auth.Infrastructure.Roles;
using Microsoft.AspNetCore.Identity;

namespace Auth.UnitTests.TestSupport;

/// <summary>
/// An in-memory <see cref="IRoleMembershipRepository"/> over the same <see cref="UserManager{TUser}"/> and store as the rest of a
/// flow test, so a role granted here is seen by the refresh, the token issuer and <c>me</c>. The application lock is a switch:
/// it is "available" unless a test makes it time out. The SQL itself is verified manually.
/// </summary>
internal sealed class InMemoryRoleMembershipRepository(UserManager<AppUser> users, InMemoryUserStore store) : IRoleMembershipRepository
{
    /// <summary>When false, <see cref="AcquireRoleLockAsync"/> reports a timeout.</summary>
    public bool LockAvailable { get; set; } = true;

    public int LockRequests { get; private set; }

    public Task<bool> AcquireRoleLockAsync(CancellationToken cancellationToken)
    {
        LockRequests++;
        return Task.FromResult(LockAvailable);
    }

    public async Task<RoleMember?> FindMemberAsync(Guid userId, CancellationToken cancellationToken)
    {
        var user = await users.FindByIdAsync(userId.ToString("D"));
        return user is null ? null : new RoleMember(user.Id, user.Email);
    }

    public Task<IReadOnlyList<string>> GetRolesAsync(Guid userId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<string>>([.. store.RolesOf(userId)]);

    public Task<int> CountUsersInRoleAsync(string role, CancellationToken cancellationToken) =>
        Task.FromResult(store.Users.Count(user => store.RolesOf(user.Id).Contains(role)));

    public Task<StaffEligibility> GetStaffEligibilityAsync(Guid userId, CancellationToken cancellationToken)
    {
        var user = store.Users.FirstOrDefault(candidate => candidate.Id == userId);
        return Task.FromResult(
            user is null
                ? StaffEligibility.EmailNotVerified
                : StaffEligibilityRule.Evaluate(
                    user.EmailConfirmed,
                    store.LoginsOf(userId).Any(login => login.Provider == GoogleAccountService.LoginProvider),
                    user.GoogleEmailAuthoritative));
    }

    public async Task AddToRoleAsync(Guid userId, string role, CancellationToken cancellationToken)
    {
        var user = await users.FindByIdAsync(userId.ToString("D")) ?? throw new InvalidOperationException("unknown user");
        (await users.AddToRoleAsync(user, role)).Succeeded.ShouldBeTrue();
    }

    public async Task RemoveFromRoleAsync(Guid userId, string role, CancellationToken cancellationToken)
    {
        var user = await users.FindByIdAsync(userId.ToString("D")) ?? throw new InvalidOperationException("unknown user");
        (await users.RemoveFromRoleAsync(user, role)).Succeeded.ShouldBeTrue();
    }

    public async Task UpdateSecurityStampAsync(Guid userId, CancellationToken cancellationToken)
    {
        var user = await users.FindByIdAsync(userId.ToString("D")) ?? throw new InvalidOperationException("unknown user");
        (await users.UpdateSecurityStampAsync(user)).Succeeded.ShouldBeTrue();
    }
}
