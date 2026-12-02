using Main.Domain.Email;
using Main.Infrastructure.Persistence;
using Main.Infrastructure.Persistence.Migrations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace Main.UnitTests.Persistence;

/// <summary>
/// The model and the <c>AddEmailOutbox</c> migration of FEAT-011 T7, read without a database: key, unique and filtered indexes, column
/// types and lengths, and (since AddContactRequests) the cascading key to the request and the de-duplication index. Applying the migration is a manual check (<c>manual-checks.md</c>).
/// </summary>
public sealed class EmailOutboxModelTests
{
    private static IEntityType Entity()
    {
        using var context = new DesignTimeMainDbContextFactory().CreateDbContext([]);
        return context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(EmailOutboxItem))!;
    }

    [Fact]
    [Trait("AC", "FEAT-011/ADR-0023")]
    public void Table_IsEmailOutboxInSchemaMain_WithABigintIdentityKey()
    {
        var entity = Entity();

        entity.GetTableName().ShouldBe("EmailOutbox");
        entity.GetSchema().ShouldBe("main");
        entity.FindPrimaryKey()!.Properties.Select(property => property.Name).ShouldBe([nameof(EmailOutboxItem.Id)]);
        var id = entity.FindProperty(nameof(EmailOutboxItem.Id))!;
        id.GetColumnType().ShouldBe("bigint");
        id.ValueGenerated.ShouldBe(ValueGenerated.OnAdd);
    }

    [Fact]
    [Trait("AC", "FEAT-011/ADR-0023")]
    public void MessageId_HasAUniqueIndex()
    {
        var index = Entity().GetIndexes().Single(candidate => candidate.GetDatabaseName() == "UX_EmailOutbox_MessageId");

        index.IsUnique.ShouldBeTrue();
        index.Properties.Select(property => property.Name).ShouldBe([nameof(EmailOutboxItem.MessageId)]);
        index.GetFilter().ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-011/ADR-0023")]
    public void NextAttemptAt_HasAFilteredIndex_ThatLeavesOutPermanentlyFailedRows()
    {
        var index = Entity().GetIndexes().Single(candidate => candidate.GetDatabaseName() == "IX_EmailOutbox_NextAttemptAt");

        index.IsUnique.ShouldBeFalse();
        index.Properties.Select(property => property.Name).ShouldBe([nameof(EmailOutboxItem.NextAttemptAt)]);
        index.GetFilter().ShouldBe("[FailedAt] IS NULL");
    }

    [Fact]
    [Trait("AC", "FEAT-011/ADR-0023")]
    public void RecipientAndCounterpart_HaveIndexesForTheErasure()
    {
        var indexes = Entity().GetIndexes().ToDictionary(index => index.GetDatabaseName()!, index => index.Properties.Select(property => property.Name).ToArray());

        indexes["IX_EmailOutbox_RecipientUserId"].ShouldBe([nameof(EmailOutboxItem.RecipientUserId)]);
        indexes["IX_EmailOutbox_CounterpartUserId"].ShouldBe([nameof(EmailOutboxItem.CounterpartUserId)]);
        indexes.Count.ShouldBe(9); // + the de-duplication index and the index of the request key (AddContactRequests) + the match dedup and notice-key indexes (AddMatchNotices) + one pending retention warning per author (AddListingRetention)
        indexes["UX_EmailOutbox_RetentionPerRecipient"].ShouldBe([nameof(EmailOutboxItem.RecipientUserId)]);
        Entity().GetIndexes().Single(index => index.GetDatabaseName() == "UX_EmailOutbox_RetentionPerRecipient").GetFilter().ShouldBe("[Kind] = 60 AND [FailedAt] IS NULL");
    }

    [Fact]
    [Trait("AC", "FEAT-011/ADR-0023")]
    public void Columns_HaveTheDesignedTypesAndNullability()
    {
        var entity = Entity();
        string Type(string name) => entity.FindProperty(name)!.GetColumnType();
        bool Nullable(string name) => entity.FindProperty(name)!.IsNullable;

        Type(nameof(EmailOutboxItem.Kind)).ShouldBe("tinyint");
        Type(nameof(EmailOutboxItem.MessageId)).ShouldBe("uniqueidentifier");
        Type(nameof(EmailOutboxItem.NextAttemptAt)).ShouldBe("datetimeoffset");
        Type(nameof(EmailOutboxItem.LastFailure)).ShouldBe("varchar(64)");
        entity.FindProperty(nameof(EmailOutboxItem.LastFailure))!.GetMaxLength().ShouldBe(64);
        entity.FindProperty(nameof(EmailOutboxItem.LastFailure))!.IsUnicode().ShouldBe(false);

        foreach (var optional in new[] { nameof(EmailOutboxItem.CounterpartUserId), nameof(EmailOutboxItem.ContactRequestId), nameof(EmailOutboxItem.LockedUntil), nameof(EmailOutboxItem.FailedAt), nameof(EmailOutboxItem.LastFailure) })
        {
            Nullable(optional).ShouldBeTrue(optional);
        }

        foreach (var required in new[] { nameof(EmailOutboxItem.MessageId), nameof(EmailOutboxItem.Kind), nameof(EmailOutboxItem.RecipientUserId), nameof(EmailOutboxItem.CreatedAt), nameof(EmailOutboxItem.Attempts), nameof(EmailOutboxItem.NextAttemptAt) })
        {
            Nullable(required).ShouldBeFalse(required);
        }
    }

    [Fact]
    [Trait("AC", "FEAT-011/ADR-0023")]
    public void TheTable_HasNoColumnForAnAddressOrText_AndOnlyTheRequestForeignKey()
    {
        var entity = Entity();

        entity.GetProperties().Select(property => property.Name).ShouldBe(
            ["Id", "MessageId", "Kind", "RecipientUserId", "CounterpartUserId", "ContactRequestId", "MatchNoticeId", "CreatedAt", "Attempts", "NextAttemptAt", "LockedUntil", "FailedAt", "LastFailure"],
            ignoreOrder: true);
        var key = entity.GetForeignKeys().Single(foreignKey => foreignKey.PrincipalEntityType.ClrType == typeof(Main.Domain.ContactRequests.ContactRequest));
        key.PrincipalEntityType.ClrType.ShouldBe(typeof(Main.Domain.ContactRequests.ContactRequest));
        key.DeleteBehavior.ShouldBe(DeleteBehavior.Cascade);
        key.Properties.Select(property => property.Name).ShouldBe([nameof(EmailOutboxItem.ContactRequestId)]);
        entity.GetNavigations().ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-011/ADR-0023")]
    public void Model_HasNoPendingChangesAfterTheAddEmailOutboxMigration()
    {
        using var context = new DesignTimeMainDbContextFactory().CreateDbContext([]);

        context.GetService<IMigrationsAssembly>().Migrations.Keys.ShouldContain(id => id.EndsWith("_AddEmailOutbox", StringComparison.Ordinal));
        context.Database.HasPendingModelChanges().ShouldBeFalse();
    }

    [Fact]
    public void Migration_Id_EndsWithTheAgreedName_AndSortsAfterAccountErasure()
    {
        var attribute = (MigrationAttribute)Attribute.GetCustomAttribute(typeof(AddEmailOutbox), typeof(MigrationAttribute))!;

        attribute.Id.ShouldEndWith("_AddEmailOutbox");
        string.CompareOrdinal(attribute.Id, "20261027165820_AccountErasure").ShouldBeGreaterThan(0);
    }

    [Fact]
    [Trait("AC", "FEAT-011/ADR-0023")]
    public void Up_CreatesOnlyTheTableAndItsFourIndexes_AndTouchesNoData()
    {
        var operations = new AddEmailOutbox().UpOperations;

        operations.OfType<CreateTableOperation>().Single().Name.ShouldBe("EmailOutbox");
        operations.OfType<CreateIndexOperation>().Select(index => index.Name).ShouldBe(
            ["IX_EmailOutbox_CounterpartUserId", "IX_EmailOutbox_NextAttemptAt", "IX_EmailOutbox_RecipientUserId", "UX_EmailOutbox_MessageId"],
            ignoreOrder: true);
        operations.Count.ShouldBe(5);
    }

    [Fact]
    [Trait("AC", "FEAT-011/ADR-0023")]
    public void Down_DropsOnlyTheTable()
    {
        var operations = new AddEmailOutbox().DownOperations;

        operations.OfType<DropTableOperation>().Single().Name.ShouldBe("EmailOutbox");
        operations.Count.ShouldBe(1);
    }
}
