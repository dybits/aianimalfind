using Auth.Infrastructure.DeletionConfirmations;
using Auth.Infrastructure.Erasure;
using Auth.Infrastructure.Persistence;
using Auth.Infrastructure.Persistence.Migrations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace Auth.UnitTests.Persistence;

/// <summary>The <c>auth.DeletionConfirmations</c> table and its migration (FEAT-012 T2, ADR-0024), read without a database.</summary>
public sealed class DeletionConfirmationModelTests : IDisposable
{
    private static readonly string[] _timeColumns = ["ErasureCompletedAt", "NextAttemptAt", "DeleteBy", "LockedUntil"];

    private readonly AuthDbContext _context = new(
        new DbContextOptionsBuilder<AuthDbContext>().UseSqlServer("Server=tcp:db.example,1433;Database=auth").Options);

    private IModel DesignModel => _context.GetService<IDesignTimeModel>().Model;

    private IEntityType Entity => DesignModel.FindEntityType(typeof(DeletionConfirmation)).ShouldNotBeNull();

    public void Dispose() => _context.Dispose();

    [Fact]
    [Trait("AC", "FEAT-012/US-1/S1")]
    public void Model_IsInTheAuthSchemaWithTheFormerUserIdAsKey()
    {
        Entity.GetSchema().ShouldBe("auth");
        Entity.GetTableName().ShouldBe("DeletionConfirmations");
        Entity.FindPrimaryKey().ShouldNotBeNull().Properties.Select(p => p.Name).ShouldBe([nameof(DeletionConfirmation.UserId)]);
        Entity.FindProperty(nameof(DeletionConfirmation.UserId)).ShouldNotBeNull().ValueGenerated.ShouldBe(ValueGenerated.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-012/US-1/S1")]
    public void Model_HasTheColumnsOfTheDesign_AndTheAddressIsTheOnlyPersonalOne()
    {
        Entity.GetProperties().Select(p => p.Name).ShouldBe(
            ["UserId", "Email", "MessageId", "ErasureCompletedAt", "NextAttemptAt", "DeleteBy", "Attempts", "LockedUntil", "LastFailure"],
            ignoreOrder: true);

        var email = Entity.FindProperty(nameof(DeletionConfirmation.Email)).ShouldNotBeNull();
        email.GetMaxLength().ShouldBe(256);
        email.IsNullable.ShouldBeFalse();

        var failure = Entity.FindProperty(nameof(DeletionConfirmation.LastFailure)).ShouldNotBeNull();
        failure.GetMaxLength().ShouldBe(64);
        failure.IsNullable.ShouldBeTrue();

        Entity.FindProperty(nameof(DeletionConfirmation.ErasureCompletedAt)).ShouldNotBeNull().IsNullable.ShouldBeTrue();
        Entity.FindProperty(nameof(DeletionConfirmation.NextAttemptAt)).ShouldNotBeNull().IsNullable.ShouldBeTrue();
        Entity.FindProperty(nameof(DeletionConfirmation.LockedUntil)).ShouldNotBeNull().IsNullable.ShouldBeTrue();
        Entity.FindProperty(nameof(DeletionConfirmation.DeleteBy)).ShouldNotBeNull().IsNullable.ShouldBeFalse();
        _timeColumns
            .Select(name => Entity.FindProperty(name)!.ClrType)
            .ShouldAllBe(type => type == typeof(DateTimeOffset) || type == typeof(DateTimeOffset?));
    }

    [Fact]
    [Trait("AC", "FEAT-012/US-1/S9")]
    public void Model_ForeignKeyPointsToUserErasures_NeverCascades_AndNotToUsers()
    {
        var key = Entity.GetForeignKeys().ShouldHaveSingleItem();

        key.PrincipalEntityType.ClrType.ShouldBe(typeof(UserErasure));
        key.Properties.Select(p => p.Name).ShouldBe([nameof(DeletionConfirmation.UserId)]);
        key.DeleteBehavior.ShouldBe(DeleteBehavior.NoAction);
        key.IsUnique.ShouldBeTrue();
        Entity.GetNavigations().ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-012/US-1/S7")]
    public void Model_TheTwentyFourHourRule_IsACheckConstraintInTheDatabase()
    {
        var checks = Entity.GetCheckConstraints().ToDictionary(check => check.Name!, check => check.Sql!);

        checks.Keys.ShouldBe(["CK_DeletionConfirmations_Due", "CK_DeletionConfirmations_Attempts", "CK_DeletionConfirmations_DeleteBy"], ignoreOrder: true);
        checks["CK_DeletionConfirmations_DeleteBy"].ShouldBe("[ErasureCompletedAt] IS NULL OR [DeleteBy] <= DATEADD(hour, 24, [ErasureCompletedAt])");
        checks["CK_DeletionConfirmations_Attempts"].ShouldBe("[Attempts] >= 0");
        checks["CK_DeletionConfirmations_Due"].ShouldContain("[ErasureCompletedAt] IS NULL AND [NextAttemptAt] IS NULL");
        checks["CK_DeletionConfirmations_Due"].ShouldContain("[ErasureCompletedAt] IS NOT NULL AND [NextAttemptAt] IS NOT NULL");
        DeletionConfirmation.MaxLifeAfterCompletion.ShouldBe(TimeSpan.FromHours(24));
    }

    [Fact]
    [Trait("AC", "FEAT-012/US-1/S6")]
    public void Model_HasAFilteredDueIndex_ADeleteByIndex_AndAUniqueMessageId()
    {
        var indexes = Entity.GetIndexes().ToDictionary(index => index.GetDatabaseName()!);

        indexes.Keys.ShouldBe(["IX_DeletionConfirmations_NextAttemptAt", "IX_DeletionConfirmations_DeleteBy", "UX_DeletionConfirmations_MessageId"], ignoreOrder: true);

        var due = indexes["IX_DeletionConfirmations_NextAttemptAt"];
        due.Properties.Select(p => p.Name).ShouldBe([nameof(DeletionConfirmation.NextAttemptAt)]);
        due.GetFilter().ShouldBe("[NextAttemptAt] IS NOT NULL");
        due.IsUnique.ShouldBeFalse();

        var deleteBy = indexes["IX_DeletionConfirmations_DeleteBy"];
        deleteBy.Properties.Select(p => p.Name).ShouldBe([nameof(DeletionConfirmation.DeleteBy)]);
        deleteBy.IsUnique.ShouldBeFalse();

        var message = indexes["UX_DeletionConfirmations_MessageId"];
        message.Properties.Select(p => p.Name).ShouldBe([nameof(DeletionConfirmation.MessageId)]);
        message.IsUnique.ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-012/US-1/S1")]
    public void Waiting_CreatesARowThatSatisfiesTheCheckConstraints()
    {
        var id = Guid.NewGuid();
        var messageId = Guid.NewGuid();
        var deleteBy = new DateTimeOffset(2026, 11, 30, 12, 0, 0, TimeSpan.Zero);

        var row = DeletionConfirmation.Waiting(id, "a@example.test", messageId, deleteBy);

        row.UserId.ShouldBe(id);
        row.Email.ShouldBe("a@example.test");
        row.MessageId.ShouldBe(messageId);
        row.DeleteBy.ShouldBe(deleteBy);
        row.ErasureCompletedAt.ShouldBeNull();
        row.NextAttemptAt.ShouldBeNull();
        row.LockedUntil.ShouldBeNull();
        row.LastFailure.ShouldBeNull();
        row.Attempts.ShouldBe(0);
    }

    [Fact]
    [Trait("AC", "FEAT-012/US-1/S1")]
    public void Migration_AddDeletionConfirmations_CreatesOneTableAndThreeIndexes_AndDownDropsIt()
    {
        var migration = new AddDeletionConfirmations();

        var create = migration.UpOperations.OfType<CreateTableOperation>().ShouldHaveSingleItem();
        create.Schema.ShouldBe("auth");
        create.Name.ShouldBe("DeletionConfirmations");
        create.CheckConstraints.Select(check => check.Name).ShouldBe(
            ["CK_DeletionConfirmations_Attempts", "CK_DeletionConfirmations_DeleteBy", "CK_DeletionConfirmations_Due"], ignoreOrder: true);
        var foreignKey = create.ForeignKeys.ShouldHaveSingleItem();
        foreignKey.PrincipalTable.ShouldBe("UserErasures");
        foreignKey.OnDelete.ShouldBe(ReferentialAction.NoAction);

        migration.UpOperations.OfType<CreateIndexOperation>().Count().ShouldBe(3);
        migration.UpOperations.Count.ShouldBe(4, "the migration is additive: no Identity table and no data statement is touched");
        migration.DownOperations.ShouldHaveSingleItem().ShouldBeOfType<DropTableOperation>().Name.ShouldBe("DeletionConfirmations");
    }

    [Fact]
    [Trait("AC", "FEAT-012/NFR-Migration")]
    public void Migration_Id_EndsWithTheAgreedName()
    {
        var attribute = (MigrationAttribute)Attribute.GetCustomAttribute(typeof(AddDeletionConfirmations), typeof(MigrationAttribute))!;

        attribute.Id.ShouldEndWith("_AddDeletionConfirmations");
    }
}
