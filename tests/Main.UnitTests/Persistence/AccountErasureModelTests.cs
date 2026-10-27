using Main.Domain.Authors;
using Main.Domain.Listings;
using Main.Domain.Moderation;
using Main.Infrastructure.Erasure;
using Main.Infrastructure.Persistence;
using Main.Infrastructure.Persistence.Migrations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.DependencyInjection;

namespace Main.UnitTests.Persistence;

/// <summary>
/// The model and the <c>AccountErasure</c> migration of FEAT-010, read without a database: nullable email columns, the tombstone check
/// constraint, no foreign key from the audit rows to listings, and the pending photo-folder table. Applying the migration is a manual check.
/// </summary>
public sealed class AccountErasureModelTests
{
    private static IModel Model()
    {
        using var context = new DesignTimeMainDbContextFactory().CreateDbContext([]);
        return context.GetService<IDesignTimeModel>().Model;
    }

    [Fact]
    [Trait("AC", "FEAT-010/BR-5")]
    public void Authors_EmailIsNullable_ErasedAtExists_AndTheTombstoneCheckConstraintIsPresent()
    {
        var author = Model().FindEntityType(typeof(Author))!;

        author.FindProperty(nameof(Author.Email))!.IsNullable.ShouldBeTrue();
        author.FindProperty(nameof(Author.ErasedAt))!.IsNullable.ShouldBeTrue();
        var check = author.GetCheckConstraints().Single(constraint => constraint.Name == "CK_Authors_Erased");
        check.Sql.ShouldContain("[ErasedAt] IS NULL AND [Email] IS NOT NULL");
        check.Sql.ShouldContain("[ErasedAt] IS NOT NULL AND [Email] IS NULL");
    }

    [Fact]
    [Trait("AC", "FEAT-010/BR-4")]
    public void ModerationActions_ActorEmailIsNullable_AndThereIsNoForeignKeyToListings()
    {
        var action = Model().FindEntityType(typeof(ModerationAction))!;

        action.FindProperty(nameof(ModerationAction.ActorEmail))!.IsNullable.ShouldBeTrue();
        action.GetForeignKeys().ShouldBeEmpty();
        action.GetNavigations().ShouldBeEmpty();
        Model().FindEntityType(typeof(Listing))!.GetReferencingForeignKeys()
            .ShouldNotContain(key => key.DeclaringEntityType.ClrType == typeof(ModerationAction));
    }

    [Fact]
    [Trait("AC", "FEAT-010/BR-4")]
    public void ModerationActions_KeepTheListingIndex()
    {
        var action = Model().FindEntityType(typeof(ModerationAction))!;

        var index = action.GetIndexes().Single(candidate => candidate.GetDatabaseName() == "IX_ModerationActions_ListingId_OccurredAt");
        index.Properties.Select(property => property.Name).ShouldBe(["ListingId", "OccurredAt"]);
    }

    [Fact]
    [Trait("AC", "FEAT-010/BR-3")]
    public void PhotoFolderErasures_KeyIsTheFormerListingId_NoForeignKeyNoNavigation_IndexOnNextAttempt()
    {
        var erasure = Model().FindEntityType(typeof(PhotoFolderErasure))!;

        erasure.FindPrimaryKey()!.Properties.Select(property => property.Name).ShouldBe([nameof(PhotoFolderErasure.ListingId)]);
        erasure.FindProperty(nameof(PhotoFolderErasure.ListingId))!.ValueGenerated.ShouldBe(ValueGenerated.Never);
        erasure.GetForeignKeys().ShouldBeEmpty();
        erasure.GetNavigations().ShouldBeEmpty();
        erasure.GetTableName().ShouldBe("PhotoFolderErasures");
        erasure.GetSchema().ShouldBe("main");
        erasure.GetIndexes().Single().Properties.Select(property => property.Name).ShouldBe([nameof(PhotoFolderErasure.NextAttemptAt)]);
        erasure.GetProperties().Select(property => property.Name).ShouldBe(["ListingId", "RequestedAt", "Attempts", "NextAttemptAt"], ignoreOrder: true);
    }

    [Fact]
    [Trait("AC", "FEAT-010/BR-3")]
    public void NothingNavigatesFromListingsToPhotoFolderErasures()
    {
        Model().FindEntityType(typeof(Listing))!.GetNavigations().ShouldNotContain(navigation => navigation.TargetEntityType.ClrType == typeof(PhotoFolderErasure));
    }

    [Fact]
    [Trait("AC", "FEAT-010/BR-3")]
    public void Model_HasNoPendingChangesAfterTheAccountErasureMigration()
    {
        using var context = new DesignTimeMainDbContextFactory().CreateDbContext([]);

        context.GetService<IMigrationsAssembly>().Migrations.Keys.ShouldContain(id => id.EndsWith("_AccountErasure", StringComparison.Ordinal));
        context.Database.HasPendingModelChanges().ShouldBeFalse();
    }

    [Fact]
    public void Migration_Id_EndsWithTheAgreedName_AndSortsAfterRemoveListingContact()
    {
        var attribute = (MigrationAttribute)Attribute.GetCustomAttribute(typeof(AccountErasure), typeof(MigrationAttribute))!;

        attribute.Id.ShouldEndWith("_AccountErasure");
        string.CompareOrdinal(attribute.Id, "20261026122129_RemoveListingContact").ShouldBeGreaterThan(0);
    }

    [Fact]
    [Trait("AC", "FEAT-010/BR-4")]
    public void Up_DropsTheModerationForeignKey_AndNeverTheIndex_AndDeletesNoData()
    {
        var operations = new AccountErasure().UpOperations;

        var dropped = operations.OfType<DropForeignKeyOperation>().Single();
        (dropped.Name, dropped.Table, dropped.Schema).ShouldBe(("FK_ModerationActions_Listings_ListingId", "ModerationActions", "main"));
        operations.OfType<DropIndexOperation>().ShouldBeEmpty();
        operations.OfType<SqlOperation>().ShouldBeEmpty();
        operations.OfType<DeleteDataOperation>().ShouldBeEmpty();
        operations.OfType<AlterColumnOperation>().Select(column => (column.Table, column.Name, column.IsNullable))
            .ShouldBe([("ModerationActions", "ActorEmail", true), ("Authors", "Email", true)], ignoreOrder: true);
        operations.OfType<AddCheckConstraintOperation>().Single().Name.ShouldBe("CK_Authors_Erased");
        operations.OfType<CreateTableOperation>().Single().Name.ShouldBe("PhotoFolderErasures");
    }

    [Fact]
    [Trait("AC", "FEAT-010/BR-4")]
    public void Down_RestoresTheForeignKeyAndTheNotNullColumns()
    {
        var operations = new AccountErasure().DownOperations;

        operations.OfType<AddForeignKeyOperation>().Single().Name.ShouldBe("FK_ModerationActions_Listings_ListingId");
        operations.OfType<AlterColumnOperation>().ShouldAllBe(column => !column.IsNullable);
        operations.OfType<DropTableOperation>().Single().Name.ShouldBe("PhotoFolderErasures");
        operations.OfType<DropCheckConstraintOperation>().Single().Name.ShouldBe("CK_Authors_Erased");
    }
}
