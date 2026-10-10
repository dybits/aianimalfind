using Auth.Infrastructure.Persistence.Migrations;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace Auth.UnitTests.Persistence;

/// <summary>The operations of the <c>RecordGoogleEmailAuthority</c> migration (SEC-F3-02), read without a database.</summary>
public sealed class RecordGoogleEmailAuthorityMigrationTests
{
    private readonly RecordGoogleEmailAuthority _migration = new();

    [Fact]
    [Trait("AC", "FEAT-003/US-5/S6")]
    public void Up_AddsOneRequiredBitColumnThatIsFalseForExistingAccounts()
    {
        var column = _migration.UpOperations.ShouldHaveSingleItem().ShouldBeOfType<AddColumnOperation>();

        column.Schema.ShouldBe("auth");
        column.Table.ShouldBe("Users");
        column.Name.ShouldBe("GoogleEmailAuthoritative");
        column.ColumnType.ShouldBe("bit");
        column.IsNullable.ShouldBeFalse();
        column.DefaultValue.ShouldBe(false);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-5/S6")]
    public void Down_DropsTheColumn()
    {
        var drop = _migration.DownOperations.ShouldHaveSingleItem().ShouldBeOfType<DropColumnOperation>();

        drop.Table.ShouldBe("Users");
        drop.Name.ShouldBe("GoogleEmailAuthoritative");
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-5/S6")]
    public void Migration_Id_EndsWithTheAgreedNameAndComesAfterTheGoogleMigration()
    {
        var attribute = (MigrationAttribute)Attribute.GetCustomAttribute(typeof(RecordGoogleEmailAuthority), typeof(MigrationAttribute))!;
        var previous = (MigrationAttribute)Attribute.GetCustomAttribute(typeof(GoogleSignInAndSessionStamp), typeof(MigrationAttribute))!;

        attribute.Id.ShouldEndWith("_RecordGoogleEmailAuthority");
        string.CompareOrdinal(attribute.Id, previous.Id).ShouldBeGreaterThan(0);
    }
}
