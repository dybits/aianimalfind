using Auth.Infrastructure.Erasure;
using Auth.Infrastructure.Persistence;
using Auth.Infrastructure.Persistence.Migrations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace Auth.UnitTests.Persistence;

/// <summary>The <c>auth.UserErasures</c> table and its migration (FEAT-010), read without a database.</summary>
public sealed class UserErasureModelTests : IDisposable
{
    private readonly AuthDbContext _context = new(
        new DbContextOptionsBuilder<AuthDbContext>().UseSqlServer("Server=tcp:db.example,1433;Database=auth").Options);

    private IModel DesignModel => _context.GetService<IDesignTimeModel>().Model;

    private IEntityType Entity => DesignModel.FindEntityType(typeof(UserErasure)).ShouldNotBeNull();

    public void Dispose() => _context.Dispose();

    [Fact]
    [Trait("AC", "FEAT-010/BR-5")]
    public void Model_UserErasure_IsInTheAuthSchemaWithTheFormerUserIdAsKey()
    {
        Entity.GetSchema().ShouldBe("auth");
        Entity.GetTableName().ShouldBe("UserErasures");
        Entity.FindPrimaryKey().ShouldNotBeNull().Properties.Select(p => p.Name).ShouldBe([nameof(UserErasure.UserId)]);
        Entity.FindProperty(nameof(UserErasure.UserId)).ShouldNotBeNull().ValueGenerated.ShouldBe(Microsoft.EntityFrameworkCore.Metadata.ValueGenerated.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-010/BR-5")]
    public void Model_UserErasure_HasNoForeignKeyAndNoNavigationToUsers()
    {
        Entity.GetForeignKeys().ShouldBeEmpty();

        // The only thing that may point at the erasure row is the temporary confirmation record of FEAT-012 (ADR-0024); nothing points to or from Users.
        var keys = DesignModel.GetEntityTypes().SelectMany(type => type.GetForeignKeys()).ToList();
        keys.Where(key => key.PrincipalEntityType == Entity).Select(key => key.DeclaringEntityType.GetTableName()).ShouldBe(["DeletionConfirmations"]);
        keys.ShouldNotContain(key => key.DeclaringEntityType == Entity);
        Entity.GetNavigations().ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-010/BR-5")]
    public void Model_UserErasure_HoldsOnlyIdsAndTimes_NoPersonalData()
    {
        Entity.GetProperties().Select(p => p.Name).ShouldBe(
            ["UserId", "RequestedAt", "MainErasedAt", "Attempts", "NextAttemptAt", "LastFailure", "Origin"],
            ignoreOrder: true);
        Entity.GetProperties().ShouldNotContain(p => p.ClrType == typeof(string));
        Entity.FindProperty(nameof(UserErasure.LastFailure)).ShouldNotBeNull().GetColumnType().ShouldBe("tinyint");
        Entity.FindProperty(nameof(UserErasure.MainErasedAt)).ShouldNotBeNull().IsNullable.ShouldBeTrue();
        Entity.FindProperty(nameof(UserErasure.RequestedAt)).ShouldNotBeNull().IsNullable.ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-010/NFR-Retry")]
    public void Model_UserErasure_HasAFilteredIndexForThePendingScanOnly()
    {
        var index = Entity.GetIndexes().ShouldHaveSingleItem();

        index.GetDatabaseName().ShouldBe("IX_UserErasures_Pending");
        index.Properties.Select(p => p.Name).ShouldBe([nameof(UserErasure.NextAttemptAt)]);
        index.GetFilter().ShouldBe("[MainErasedAt] IS NULL");
        index.IsUnique.ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-010/NFR-Retry")]
    public void Model_UserErasure_HasTheDoneOrPendingCheckConstraint()
    {
        var check = Entity.GetCheckConstraints().ShouldHaveSingleItem();

        check.Name.ShouldBe("CK_UserErasures_Done");
        check.Sql.ShouldContain("[MainErasedAt] IS NULL AND [NextAttemptAt] IS NOT NULL");
        check.Sql.ShouldContain("[MainErasedAt] IS NOT NULL AND [NextAttemptAt] IS NULL");
    }

    [Fact]
    [Trait("AC", "FEAT-010/NFR-Retry")]
    public void Pending_CreatesADueRowThatSatisfiesTheCheckConstraint()
    {
        var now = new DateTimeOffset(2026, 10, 27, 12, 0, 0, TimeSpan.Zero);
        var id = Guid.NewGuid();

        var row = UserErasure.Pending(id, now);

        row.UserId.ShouldBe(id);
        row.RequestedAt.ShouldBe(now);
        row.NextAttemptAt.ShouldBe(now);
        row.MainErasedAt.ShouldBeNull();
        row.Attempts.ShouldBe(0);
        row.LastFailure.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-010/BR-5")]
    public void Migration_AddUserErasures_CreatesOneTableWithoutAForeignKey_AndDownDropsIt()
    {
        var migration = new AddUserErasures();

        var create = migration.UpOperations.OfType<CreateTableOperation>().ShouldHaveSingleItem();
        create.Schema.ShouldBe("auth");
        create.Name.ShouldBe("UserErasures");
        create.ForeignKeys.ShouldBeEmpty();
        create.CheckConstraints.ShouldHaveSingleItem().Name.ShouldBe("CK_UserErasures_Done");
        migration.UpOperations.OfType<CreateIndexOperation>().ShouldHaveSingleItem().Filter.ShouldBe("[MainErasedAt] IS NULL");
        migration.UpOperations.Count.ShouldBe(2, "the migration is additive: no Identity table is touched");
        migration.DownOperations.ShouldHaveSingleItem().ShouldBeOfType<DropTableOperation>().Name.ShouldBe("UserErasures");
    }

    [Fact]
    [Trait("AC", "FEAT-010/BR-5")]
    public void Migration_Id_EndsWithTheAgreedName()
    {
        var attribute = (MigrationAttribute)Attribute.GetCustomAttribute(typeof(AddUserErasures), typeof(MigrationAttribute))!;

        attribute.Id.ShouldEndWith("_AddUserErasures");
    }
}
