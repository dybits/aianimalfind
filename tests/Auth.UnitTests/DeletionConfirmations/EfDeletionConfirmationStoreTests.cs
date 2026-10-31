using Auth.Infrastructure.DeletionConfirmations;
using Auth.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Auth.UnitTests.DeletionConfirmations;

/// <summary>The shape of the confirmation queries (translated to SQL text only, never executed). The statements themselves are manual checks.</summary>
public sealed class EfDeletionConfirmationStoreTests : IDisposable
{
    private readonly AuthDbContext _db = new(new DbContextOptionsBuilder<AuthDbContext>().UseSqlServer(DesignTimeAuthDbContextFactory.PlaceholderConnectionString).Options);

    public void Dispose() => _db.Dispose();

    private EfDeletionConfirmationStore NewStore() => new(_db, Options.Create(new DeletionConfirmationOptions()));

    [Fact]
    [Trait("AC", "FEAT-012/US-1/S3")]
    public void CompletedButNotDue_JoinsTheErasureRowThatMainConfirmed_AndReadsNoAddress()
    {
        var sql = NewStore().CompletedButNotDue().ToQueryString();

        sql.ShouldContain("[auth].[DeletionConfirmations]");
        sql.ShouldContain("[auth].[UserErasures]");
        sql.ShouldContain("JOIN");
        sql.ShouldContain("[ErasureCompletedAt] IS NULL");
        sql.ShouldContain("[MainErasedAt] IS NOT NULL");
        sql.ShouldNotContain("Email", Case.Insensitive);
        _db.ChangeTracker.Entries().ShouldBeEmpty();
    }
}
