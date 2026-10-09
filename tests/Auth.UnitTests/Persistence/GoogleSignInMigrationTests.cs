using Auth.Infrastructure.Persistence.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace Auth.UnitTests.Persistence;

/// <summary>The operations of the <c>GoogleSignInAndSessionStamp</c> migration, read without a database.</summary>
public sealed class GoogleSignInMigrationTests
{
    private readonly GoogleSignInAndSessionStamp _migration = new();

    [Fact]
    [Trait("AC", "FEAT-003/US-3/S2")]
    public void Up_AddsTheStampHashColumnWithThirtyTwoZeroBytesForExistingRows()
    {
        var column = _migration.UpOperations.OfType<AddColumnOperation>().Single();

        column.Table.ShouldBe("RefreshSessions");
        column.Schema.ShouldBe("auth");
        column.Name.ShouldBe("StampHash");
        column.ColumnType.ShouldBe("binary(32)");
        column.IsNullable.ShouldBeFalse();
        column.DefaultValue.ShouldBe(new byte[32]);
    }

    [Fact]
    [Trait("AC", "FEAT-003/BR-2")]
    public void Up_CreatesTheUniqueUserProviderIndexTheLedgerTableAndItsExpiryIndex()
    {
        var indexes = _migration.UpOperations.OfType<CreateIndexOperation>().ToList();
        var ledger = _migration.UpOperations.OfType<CreateTableOperation>().Single();

        ledger.Name.ShouldBe("GoogleSignInRedemptions");
        ledger.Schema.ShouldBe("auth");
        ledger.PrimaryKey!.Columns.ShouldBe(["Nonce"]);
        indexes.Single(index => index.Name == "UX_UserLogins_UserId_LoginProvider").IsUnique.ShouldBeTrue();
        indexes.Single(index => index.Name == "UX_UserLogins_UserId_LoginProvider").Columns.ShouldBe(["UserId", "LoginProvider"]);
        indexes.Single(index => index.Name == "IX_GoogleSignInRedemptions_ExpiresAt").IsUnique.ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-3/S2")]
    public void Up_IsAdditiveOnly_TheOnlyDropIsTheRedundantIdentityIndex()
    {
        _migration.UpOperations.OfType<DropIndexOperation>().Select(drop => drop.Name).ShouldBe(["IX_UserLogins_UserId"]);
        _migration.UpOperations.OfType<DropTableOperation>().ShouldBeEmpty();
        _migration.UpOperations.OfType<DropColumnOperation>().ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-3/S2")]
    public void Down_DropsTheTableTheUniqueIndexAndTheColumnAndRestoresTheIdentityIndex()
    {
        _migration.DownOperations.OfType<DropTableOperation>().Select(drop => drop.Name).ShouldBe(["GoogleSignInRedemptions"]);
        _migration.DownOperations.OfType<DropIndexOperation>().Select(drop => drop.Name).ShouldBe(["UX_UserLogins_UserId_LoginProvider"]);
        _migration.DownOperations.OfType<DropColumnOperation>().Select(drop => drop.Name).ShouldBe(["StampHash"]);
        _migration.DownOperations.OfType<CreateIndexOperation>().Select(index => index.Name).ShouldBe(["IX_UserLogins_UserId"]);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-3/S2")]
    public void Migration_Id_EndsWithTheAgreedName()
    {
        var attribute = (Microsoft.EntityFrameworkCore.Migrations.MigrationAttribute)Attribute.GetCustomAttribute(typeof(GoogleSignInAndSessionStamp), typeof(Microsoft.EntityFrameworkCore.Migrations.MigrationAttribute))!;

        attribute.Id.ShouldEndWith("_GoogleSignInAndSessionStamp");
    }
}
