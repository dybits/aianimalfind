using Main.Domain.Listings;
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
/// The operations of the <c>RemoveListingContact</c> migration (FEAT-008 US-5, ADR-0020), read without a database: erase UPDATE, drop of the
/// phone constraint, drop of both columns, table rebuild, in that order and nothing else. Applying it is manual check M4.
/// </summary>
public sealed class RemoveListingContactMigrationTests
{
    private readonly RemoveListingContact _migration = new();

    [Fact]
    [Trait("AC", "FEAT-008/US-5/S7")]
    public void Migration_Id_EndsWithTheAgreedName_AndSortsAfterAddFoundWhereNow()
    {
        var attribute = (MigrationAttribute)Attribute.GetCustomAttribute(typeof(RemoveListingContact), typeof(MigrationAttribute))!;

        attribute.Id.ShouldEndWith("_RemoveListingContact");
        string.CompareOrdinal(attribute.Id, "20261026095906_AddFoundWhereNow").ShouldBeGreaterThan(0);
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-5/S7")]
    public void Up_IsEraseThenConstraintThenBothColumnsThenRebuild_AndNothingElse()
    {
        var operations = _migration.UpOperations;

        operations.Count.ShouldBe(5);
        operations[0].ShouldBeOfType<SqlOperation>();
        var constraint = operations[1].ShouldBeOfType<DropCheckConstraintOperation>();
        (constraint.Name, constraint.Table, constraint.Schema).ShouldBe(("CK_Listings_ContactPhone", "Listings", "main"));
        var phone = operations[2].ShouldBeOfType<DropColumnOperation>();
        (phone.Name, phone.Table, phone.Schema).ShouldBe(("ContactPhone", "Listings", "main"));
        var email = operations[3].ShouldBeOfType<DropColumnOperation>();
        (email.Name, email.Table, email.Schema).ShouldBe(("ShowEmail", "Listings", "main"));
        operations[4].ShouldBeOfType<SqlOperation>();
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-5/S7")]
    public void Up_EraseStatement_ClearsOnlyThePhoneAndTheFlag_OnlyWhereTheyAreSet()
    {
        var sql = _migration.UpOperations.OfType<SqlOperation>().First().Sql;

        sql.ShouldBe("UPDATE [main].[Listings] SET [ContactPhone] = NULL, [ShowEmail] = 0 WHERE [ContactPhone] IS NOT NULL OR [ShowEmail] = 1;");
        sql.ShouldNotContain("DELETE", Case.Insensitive);
        sql.ShouldNotContain("Status");
        sql.ShouldNotContain("IsDeleted");
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-5/S7")]
    public void Up_RebuildsTheTableLast_SoTheDroppedBytesDoNotLinger()
    {
        _migration.UpOperations.OfType<SqlOperation>().Last().Sql.ShouldBe("ALTER TABLE [main].[Listings] REBUILD;");
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-5/S7")]
    public void Down_ReAddsEmptyColumnsAndTheConstraint_ButNeverRestoresData()
    {
        var operations = _migration.DownOperations;

        operations.OfType<SqlOperation>().ShouldBeEmpty();
        var phone = operations.OfType<AddColumnOperation>().Single(column => column.Name == "ContactPhone");
        (phone.ColumnType, phone.IsNullable, phone.MaxLength).ShouldBe(("varchar(16)", true, 16));
        var email = operations.OfType<AddColumnOperation>().Single(column => column.Name == "ShowEmail");
        (email.ColumnType, email.IsNullable, email.DefaultValue).ShouldBe(("bit", false, false));
        operations.OfType<AddCheckConstraintOperation>().Single().Name.ShouldBe("CK_Listings_ContactPhone");
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-5/S7")]
    public void Model_HasNoPendingChanges_AndNoContactProperty()
    {
        using var context = new DesignTimeMainDbContextFactory().CreateDbContext([]);

        context.GetService<IMigrationsAssembly>().Migrations.Keys.ShouldContain(id => id.EndsWith("_RemoveListingContact", StringComparison.Ordinal));
        context.Database.HasPendingModelChanges().ShouldBeFalse();

        var listing = context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(Listing))!;
        listing.GetProperties().Select(property => property.Name).ToList().ShouldNotContain("ShowEmail");
        listing.GetProperties().Select(property => property.Name).ToList().ShouldNotContain("ContactPhone");
        listing.GetCheckConstraints().Select(check => check.Name).ShouldNotContain("CK_Listings_ContactPhone");
    }
}
