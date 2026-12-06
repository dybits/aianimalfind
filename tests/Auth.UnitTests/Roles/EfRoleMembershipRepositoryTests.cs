using Auth.Infrastructure.Persistence;
using Auth.Infrastructure.Roles;
using Microsoft.EntityFrameworkCore;

namespace Auth.UnitTests.Roles;

/// <summary>
/// What can be pinned about the SQL side of role management without a database: the constant lock statement, the guard that the lock
/// needs an open transaction, and the shape of the read queries (translated to SQL text only, never executed). The lock itself,
/// the revoke and the last-Admin 409 are verified by the manual checks (session GB).
/// </summary>
public sealed class EfRoleMembershipRepositoryTests : IDisposable
{
    private readonly AuthDbContext _db = new(new DbContextOptionsBuilder<AuthDbContext>().UseSqlServer(DesignTimeAuthDbContextFactory.PlaceholderConnectionString).Options);

    public void Dispose() => _db.Dispose();

    [Fact]
    [Trait("AC", "FEAT-003/US-6/S5")]
    public void LockSql_IsTheConstantExclusiveTransactionOwnedLockWithAFiveSecondTimeout()
    {
        EfRoleMembershipRepository.LockSql.ShouldBe(
            "EXEC @result = sp_getapplock @Resource = N'auth.role-membership', @LockMode = N'Exclusive', @LockOwner = N'Transaction', @LockTimeout = 5000;");
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-6/S5")]
    public async Task AcquireRoleLock_WithoutAnOpenTransaction_FailsBeforeAnyDatabaseCall()
    {
        var repository = new EfRoleMembershipRepository(_db);

        await Should.ThrowAsync<InvalidOperationException>(() => repository.AcquireRoleLockAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    [Trait("AC", "FEAT-030/US-1/S1")]
    public void EligibilityFacts_ReadsTheConfirmedFlagTheAuthorityAndAGoogleLogin()
    {
        var sql = new EfRoleMembershipRepository(_db).EligibilityFacts(Guid.NewGuid()).ToQueryString();

        sql.ShouldContain("[EmailConfirmed]");
        sql.ShouldContain("[GoogleEmailAuthoritative]");
        sql.ShouldContain("EXISTS");
        sql.ShouldContain("[auth].[UserLogins]");
        sql.ShouldContain("[LoginProvider] = N'Google'");
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-6/S4")]
    public void MembersOf_CountsAccountsThroughTheRoleName()
    {
        var sql = new EfRoleMembershipRepository(_db).MembersOf("Admin").ToQueryString();

        sql.ShouldContain("[auth].[UserRoles]");
        sql.ShouldContain("[auth].[Roles]");
        sql.ShouldContain("N'Admin'");
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-8/S3")]
    public void RoleNamesOf_ReadsTheNamesOfTheRolesOfOneAccount()
    {
        var sql = new EfRoleMembershipRepository(_db).RoleNamesOf(Guid.Parse("11111111-1111-1111-1111-111111111111")).ToQueryString();

        sql.ShouldContain("[auth].[UserRoles]");
        sql.ShouldContain("'11111111-1111-1111-1111-111111111111'");
        sql.ShouldContain("[Name]");
    }
}
