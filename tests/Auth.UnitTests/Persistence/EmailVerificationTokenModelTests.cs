using Auth.Infrastructure.EmailVerification;
using Auth.Infrastructure.Identity;
using Auth.Infrastructure.Persistence;
using Auth.Infrastructure.Persistence.Migrations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace Auth.UnitTests.Persistence;

/// <summary>The <c>auth.EmailVerificationTokens</c> table and its migration (FEAT-013 T2, ADR-0025), read without a database.</summary>
public sealed class EmailVerificationTokenModelTests : IDisposable
{
    private readonly AuthDbContext _context = new(
        new DbContextOptionsBuilder<AuthDbContext>().UseSqlServer("Server=tcp:db.example,1433;Database=auth").Options);

    private IEntityType Entity => _context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(EmailVerificationToken)).ShouldNotBeNull();

    public void Dispose() => _context.Dispose();

    [Fact]
    [Trait("AC", "FEAT-013/US-1/S1")]
    public void Model_IsInTheAuthSchema_WithASequentialGuidKey()
    {
        Entity.GetSchema().ShouldBe("auth");
        Entity.GetTableName().ShouldBe("EmailVerificationTokens");
        Entity.FindPrimaryKey().ShouldNotBeNull().Properties.Select(p => p.Name).ShouldBe(["Id"]);
        Entity.FindProperty("Id").ShouldNotBeNull().ValueGenerated.ShouldBe(ValueGenerated.OnAdd);
    }

    [Fact]
    [Trait("AC", "FEAT-013/NFR-Privacy")]
    public void Model_HasNoAddressAndNoTokenText_OnlyHashAndTimes()
    {
        Entity.GetProperties().Select(p => p.Name).ShouldBe(
            ["Id", "UserId", "TokenHash", "IssuedAt", "ExpiresAt", "ConsumedAt", "SupersededAt"], ignoreOrder: true);

        var hash = Entity.FindProperty(nameof(EmailVerificationToken.TokenHash)).ShouldNotBeNull();
        hash.GetColumnType().ShouldBe("binary(32)");
        hash.IsNullable.ShouldBeFalse();
        Entity.FindProperty(nameof(EmailVerificationToken.ConsumedAt)).ShouldNotBeNull().IsNullable.ShouldBeTrue();
        Entity.FindProperty(nameof(EmailVerificationToken.SupersededAt)).ShouldNotBeNull().IsNullable.ShouldBeTrue();
        Entity.FindProperty(nameof(EmailVerificationToken.IssuedAt)).ShouldNotBeNull().ClrType.ShouldBe(typeof(DateTimeOffset));
        Entity.FindProperty(nameof(EmailVerificationToken.ExpiresAt)).ShouldNotBeNull().ClrType.ShouldBe(typeof(DateTimeOffset));
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-2/S3")]
    public void Model_HasAUniqueHashIndex_AndAUserIssuedIndex()
    {
        var indexes = Entity.GetIndexes().ToDictionary(index => index.GetDatabaseName()!);

        indexes.Keys.ShouldBe(["IX_EmailVerificationTokens_TokenHash", "IX_EmailVerificationTokens_UserId_IssuedAt"], ignoreOrder: true);
        indexes["IX_EmailVerificationTokens_TokenHash"].IsUnique.ShouldBeTrue();
        indexes["IX_EmailVerificationTokens_TokenHash"].Properties.Select(p => p.Name).ShouldBe(["TokenHash"]);
        indexes["IX_EmailVerificationTokens_UserId_IssuedAt"].IsUnique.ShouldBeFalse();
        indexes["IX_EmailVerificationTokens_UserId_IssuedAt"].Properties.Select(p => p.Name).ShouldBe(["UserId", "IssuedAt"]);
    }

    [Fact]
    [Trait("AC", "FEAT-013/NFR-Privacy")]
    public void Model_ForeignKeyPointsToUsers_AndCascades()
    {
        var key = Entity.GetForeignKeys().ShouldHaveSingleItem();

        key.PrincipalEntityType.ClrType.ShouldBe(typeof(AppUser));
        key.Properties.Select(p => p.Name).ShouldBe(["UserId"]);
        key.DeleteBehavior.ShouldBe(DeleteBehavior.Cascade);
    }

    [Fact]
    [Trait("AC", "FEAT-013/US-2/S3")]
    public void Model_StateRules_AreCheckConstraintsInTheDatabase()
    {
        var checks = Entity.GetCheckConstraints().ToDictionary(check => check.Name!, check => check.Sql!);

        checks.Keys.ShouldBe(["CK_EmailVerificationTokens_Expiry", "CK_EmailVerificationTokens_State"], ignoreOrder: true);
        checks["CK_EmailVerificationTokens_Expiry"].ShouldBe("[ExpiresAt] > [IssuedAt]");
        checks["CK_EmailVerificationTokens_State"].ShouldBe("NOT ([ConsumedAt] IS NOT NULL AND [SupersededAt] IS NOT NULL)");
    }

    [Fact]
    [Trait("AC", "FEAT-013/NFR-Migration")]
    public void Migration_IsAdditive_AndDownDropsOnlyTheTable()
    {
        var migration = new AddEmailVerificationTokens();

        var create = migration.UpOperations.OfType<CreateTableOperation>().ShouldHaveSingleItem();
        create.Schema.ShouldBe("auth");
        create.Name.ShouldBe("EmailVerificationTokens");
        var foreignKey = create.ForeignKeys.ShouldHaveSingleItem();
        foreignKey.PrincipalTable.ShouldBe("Users");
        foreignKey.OnDelete.ShouldBe(ReferentialAction.Cascade);
        migration.UpOperations.OfType<CreateIndexOperation>().Count().ShouldBe(2);
        migration.UpOperations.Count.ShouldBe(3, "no Identity table and no data statement is touched");
        migration.DownOperations.ShouldHaveSingleItem().ShouldBeOfType<DropTableOperation>().Name.ShouldBe("EmailVerificationTokens");
        ((MigrationAttribute)Attribute.GetCustomAttribute(typeof(AddEmailVerificationTokens), typeof(MigrationAttribute))!).Id
            .ShouldEndWith("_AddEmailVerificationTokens");
    }
}
