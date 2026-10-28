using Main.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Main.UnitTests.Persistence;

/// <summary>
/// What can be pinned about the SQL side of the unit of work without a database: the constant lock statement, the parameterised
/// resource name, the guard that the lock needs an open transaction and the reading of the lock result. The lock itself is
/// verified by the manual checks (session MA, daily limit under load).
/// </summary>
public sealed class EfUnitOfWorkTests : IDisposable
{
    private readonly MainDbContext _db = new DesignTimeMainDbContextFactory().CreateDbContext([]);

    public void Dispose() => _db.Dispose();

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S7")]
    public void LockSql_IsTheConstantExclusiveTransactionOwnedLockWithAFiveSecondTimeoutAndAParameterisedResource()
    {
        EfUnitOfWork.LockSql.ShouldBe(
            "EXEC @result = sp_getapplock @Resource = @resource, @LockMode = N'Exclusive', @LockOwner = N'Transaction', @LockTimeout = 5000;");
    }

    [Fact]
    [Trait("AC", "FEAT-011/BR-6")]
    public void ListingLockResource_IsAFixedPrefixAndTheCanonicalGuidOnly()
    {
        var id = Guid.Parse("0f8fad5b-d9cb-469f-a165-70867728950e");

        EfUnitOfWork.ListingLockResource(id).ShouldBe("main.contact-listing:0f8fad5b-d9cb-469f-a165-70867728950e");
        EfUnitOfWork.ListingLockResource(id).ShouldNotBe(EfUnitOfWork.LockResource(id));
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S7")]
    public void LockResource_IsAFixedPrefixAndTheCanonicalGuidOnly()
    {
        var userId = Guid.Parse("0f8fad5b-d9cb-469f-a165-70867728950e");

        EfUnitOfWork.LockResource(userId).ShouldBe("main.listing-quota:0f8fad5b-d9cb-469f-a165-70867728950e");
        EfUnitOfWork.LockResource(userId).Length.ShouldBeLessThan(255);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S7")]
    public async Task AcquireUserQuotaLock_WithoutAnOpenTransaction_FailsBeforeAnyDatabaseCall()
    {
        var unitOfWork = new EfUnitOfWork(_db);

        await Should.ThrowAsync<InvalidOperationException>(() => unitOfWork.AcquireUserQuotaLockAsync(Guid.NewGuid(), TestContext.Current.CancellationToken));
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-1/S7")]
    [InlineData(0, true)]
    [InlineData(1, true)]
    [InlineData(-1, false)]
    [InlineData(-2, false)]
    [InlineData(-3, false)]
    [InlineData(-999, false)]
    public void IsGranted_ReadsTheReturnCodeOfTheLockProcedure(int code, bool granted)
    {
        EfUnitOfWork.IsGranted(code).ShouldBe(granted);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S7")]
    public void IsGranted_ANullOrNonNumericResult_IsNotGranted()
    {
        EfUnitOfWork.IsGranted(null).ShouldBeFalse();
        EfUnitOfWork.IsGranted(DBNull.Value).ShouldBeFalse();
        EfUnitOfWork.IsGranted("0").ShouldBeFalse();
    }

    [Fact]
    public async Task RunAsync_NullOperation_Throws()
    {
        await Should.ThrowAsync<ArgumentNullException>(() => new EfUnitOfWork(_db).RunAsync(null!, TestContext.Current.CancellationToken));
    }
}
