using Auth.Infrastructure.EmailVerification;
using Auth.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Auth.UnitTests.EmailVerification;

/// <summary>The shape of the verification queries (translated to SQL text only, never executed). Locks and concurrency are manual checks.</summary>
public sealed class EfEmailVerificationStoreTests : IDisposable
{
    private static readonly DateTimeOffset _now = new(2026, 11, 1, 10, 0, 0, TimeSpan.Zero);
    private static readonly Guid _user = Guid.Parse("11111111-2222-3333-4444-555555555555");

    private readonly AuthDbContext _db = new(new DbContextOptionsBuilder<AuthDbContext>().UseSqlServer(DesignTimeAuthDbContextFactory.PlaceholderConnectionString).Options);

    public void Dispose() => _db.Dispose();

    private EfEmailVerificationStore NewStore() => new(_db);

    [Fact]
    [Trait("AC", "FEAT-013/US-3/S1")]
    public void LockedAccount_TakesAnUpdateLockOnTheUserRow_AndReadsOnlyAddressAndState()
    {
        var sql = NewStore().LockedAccount(_user).ToQueryString();

        sql.ShouldContain("WITH (UPDLOCK, ROWLOCK)");
        sql.ShouldContain("[auth].[Users]");
        sql.ShouldContain("[Email]");
        sql.ShouldContain("[EmailConfirmed]");
        sql.ShouldNotContain("PasswordHash");
        sql.ShouldNotContain("SecurityStamp", Case.Sensitive);
        _db.ChangeTracker.Entries().ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-2/S2")]
    public void LockedLink_FindsByTheHashParameter_WithAnUpdateLock_AndSelectsNoHash()
    {
        var sql = NewStore().LockedLink(new byte[32]).ToQueryString();

        sql.ShouldContain("WITH (UPDLOCK, ROWLOCK)");
        sql.ShouldContain("[auth].[EmailVerificationTokens]");
        sql.ShouldContain("[TokenHash] = @");
        sql.ShouldContain("[ConsumedAt]");
        sql.ShouldContain("[SupersededAt]");
        sql.Split("FROM")[0].ShouldNotContain("[TokenHash]", Case.Sensitive);
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-3/S3")]
    public void IssuedInWindow_FiltersByUserAndTime_OldestFirst_AndReadsOneColumn()
    {
        var sql = NewStore().IssuedInWindow(_user, _now).ToQueryString();

        sql.ShouldContain("[e].[UserId] = @");
        sql.ShouldContain("[e].[IssuedAt] > @");
        sql.ShouldContain("ORDER BY [e].[IssuedAt]");
        sql.ShouldNotContain("TokenHash");
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-3/S1")]
    public void OpenLinks_AreTheOnesNeitherUsedNorReplaced()
    {
        var sql = NewStore().OpenLinks(_user).ToQueryString();

        sql.ShouldContain("[e].[UserId] = @");
        sql.ShouldContain("[e].[ConsumedAt] IS NULL");
        sql.ShouldContain("[e].[SupersededAt] IS NULL");
    }

    [Fact]
    [Trait("AC", "FEAT-013/NFR-Privacy")]
    public async Task IssueAsync_RejectsANullHash()
    {
        await Should.ThrowAsync<ArgumentNullException>(() => NewStore().IssueAsync(_user, null!, _now, _now, _now, TestContext.Current.CancellationToken));
    }
}
