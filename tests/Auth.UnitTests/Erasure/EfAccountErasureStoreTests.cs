using Auth.Infrastructure.DeletionConfirmations;
using Auth.Infrastructure.Erasure;
using Auth.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Moq;

namespace Auth.UnitTests.Erasure;

/// <summary>
/// What can be pinned about the SQL side of the erasure without a database: the user delete is one set-based statement filtered
/// by the id. The cascades and the real primary key violation are manual checks.
/// </summary>
public sealed class EfAccountErasureStoreTests : IDisposable
{
    private readonly AuthDbContext _db = new(new DbContextOptionsBuilder<AuthDbContext>().UseSqlServer(DesignTimeAuthDbContextFactory.PlaceholderConnectionString).Options);

    private readonly DeletionConfirmationOptions _options = new();

    public void Dispose() => _db.Dispose();

    private EfAccountErasureStore NewStore() => new(_db, Mock.Of<IUniqueConstraintDetector>(), Options.Create(_options));

    [Fact]
    [Trait("AC", "FEAT-010/US-1/S1")]
    public void DeleteUserQuery_SelectsExactlyTheOneUserById_WithABoundParameter_AndTracksNothing()
    {
        var id = Guid.Parse("11111111-2222-3333-4444-555555555555");
        var store = NewStore();

        var sql = store.DeleteUserQuery(id).ToQueryString();

        sql.ShouldContain("[auth].[Users]");
        sql.ShouldContain("WHERE [u].[Id] = @");
        sql.ShouldContain("DECLARE @", customMessage: "the id is a declared parameter, not part of the statement text");
        sql.Split("WHERE")[1].ShouldNotContain("11111111-2222-3333-4444-555555555555");
        _db.ChangeTracker.Entries().ShouldBeEmpty();
    }

    private static readonly DateTimeOffset _now = new(2026, 11, 1, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    [Trait("AC", "FEAT-012/US-1/S4")]
    public void ConfirmationSourceQuery_ReadsTwoColumnsOfExactlyTheOneUser_WithABoundParameter_AndTracksNothing()
    {
        var id = Guid.Parse("11111111-2222-3333-4444-555555555555");

        var sql = NewStore().ConfirmationSourceQuery(id).ToQueryString();

        sql.ShouldContain("SELECT [u].[Email], [u].[EmailConfirmed]");
        sql.ShouldContain("FROM [auth].[Users] AS [u]");
        sql.ShouldContain("WHERE [u].[Id] = @");
        sql.ShouldNotContain("PasswordHash");
        sql.Split("WHERE")[1].ShouldNotContain("11111111-2222-3333-4444-555555555555");
        _db.ChangeTracker.Entries().ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-012/US-1/S1")]
    public void BuildConfirmation_ForAConfirmedAddress_IsAWaitingRowWithTheThirtyDayStop_AndNoHtmlOrCompletion()
    {
        var id = Guid.NewGuid();

        var row = NewStore().BuildConfirmation(id, new ConfirmationSource("  gina@gmail.com ", EmailConfirmed: true), _now).ShouldNotBeNull();

        row.UserId.ShouldBe(id);
        row.Email.ShouldBe("gina@gmail.com");
        row.MessageId.ShouldNotBe(Guid.Empty);
        row.DeleteBy.ShouldBe(_now + TimeSpan.FromDays(30));
        row.ErasureCompletedAt.ShouldBeNull();
        row.NextAttemptAt.ShouldBeNull();
        row.LockedUntil.ShouldBeNull();
        row.Attempts.ShouldBe(0);
        row.LastFailure.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-012/US-1/S10")]
    public void BuildConfirmation_UsesTheConfiguredMaxWait_AndAFreshMessageIdEachTime()
    {
        _options.MaxWaitForErasure = TimeSpan.FromDays(7);
        var store = NewStore();
        var source = new ConfirmationSource("gina@gmail.com", EmailConfirmed: true);

        var first = store.BuildConfirmation(Guid.NewGuid(), source, _now).ShouldNotBeNull();
        var second = store.BuildConfirmation(Guid.NewGuid(), source, _now).ShouldNotBeNull();

        first.DeleteBy.ShouldBe(_now.AddDays(7));
        first.MessageId.ShouldNotBe(second.MessageId);
    }

    [Theory]
    [Trait("AC", "FEAT-012/US-1/S4")]
    [InlineData("gina@gmail.com", false)]
    [InlineData(null, true)]
    [InlineData("", true)]
    [InlineData("   ", true)]
    public void BuildConfirmation_ForAnUnconfirmedOrEmptyAddress_IsNull(string? address, bool confirmed)
    {
        NewStore().BuildConfirmation(Guid.NewGuid(), new ConfirmationSource(address, confirmed), _now).ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-012/US-1/S4")]
    public void BuildConfirmation_ForNoUserOrAnAddressLongerThanTheColumn_IsNull()
    {
        var tooLong = new string('a', 250) + "@example.test";

        NewStore().BuildConfirmation(Guid.NewGuid(), null, _now).ShouldBeNull();
        NewStore().BuildConfirmation(Guid.NewGuid(), new ConfirmationSource(tooLong, EmailConfirmed: true), _now).ShouldBeNull();
    }
}
