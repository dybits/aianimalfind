using Auth.Infrastructure.Identity;
using Auth.Infrastructure.Persistence;
using Auth.Infrastructure.Tokens;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.ValueGeneration;

namespace Auth.UnitTests.Persistence;

/// <summary>Inspects the EF Core model and migration without opening a database connection.</summary>
public sealed class AuthDbContextModelTests : IDisposable
{
    private readonly AuthDbContext _context = new(
        new DbContextOptionsBuilder<AuthDbContext>().UseSqlServer("Server=tcp:db.example,1433;Database=auth").Options);

    private IModel DesignModel => _context.GetService<IDesignTimeModel>().Model;

    public void Dispose() => _context.Dispose();

    [Fact]
    [Trait("AC", "US-2/S3")]
    public void Model_Tables_AreIdentityTablesInSchemaAuthWithoutAspNetPrefix()
    {
        var tables = DesignModel.GetRelationalModel().Tables.Select(table => (table.Schema, table.Name)).ToList();

        tables.ShouldAllBe(table => table.Schema == "auth");
        tables.Select(table => table.Name).ShouldBe(
            ["RefreshSessions", "RefreshTokens", "RoleClaims", "Roles", "UserClaims", "UserLogins", "UserRoles", "Users", "UserTokens"],
            ignoreOrder: true);
    }

    [Fact]
    [Trait("AC", "BR-9")]
    public void Model_User_HasNoPhoneNumberColumns()
    {
        var user = DesignModel.FindEntityType(typeof(AppUser)).ShouldNotBeNull();

        user.FindProperty(nameof(AppUser.PhoneNumber)).ShouldBeNull();
        user.FindProperty(nameof(AppUser.PhoneNumberConfirmed)).ShouldBeNull();
        user.FindProperty(nameof(AppUser.CreatedAt)).ShouldNotBeNull().IsNullable.ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "US-4/S3")]
    public void Model_NormalizedEmail_HasUniqueFilteredIndex()
    {
        var user = DesignModel.FindEntityType(typeof(AppUser)).ShouldNotBeNull();

        var index = user.GetIndexes().Where(i => i.Properties.Select(p => p.Name).SequenceEqual([nameof(AppUser.NormalizedEmail)])).ShouldHaveSingleItem();

        index.IsUnique.ShouldBeTrue();
        index.GetFilter().ShouldBe("[NormalizedEmail] IS NOT NULL");
    }

    [Fact]
    [Trait("AC", "US-9/S1")]
    public void Model_RoleSeed_IsExactlyUserModeratorAdminWithFixedIds()
    {
        var role = DesignModel.FindEntityType(typeof(AppRole)).ShouldNotBeNull();

        var seeded = role.GetSeedData().Select(row => ((Guid)row[nameof(AppRole.Id)]!, (string)row[nameof(AppRole.Name)]!)).ToList();

        seeded.Select(row => row.Item2).ShouldBe(["User", "Moderator", "Admin"], ignoreOrder: true);
        seeded.Select(row => row.Item1).Distinct().Count().ShouldBe(3);
        seeded.ShouldBe([.. RoleNames.Seed.Select(seed => (seed.Id, seed.Name))], ignoreOrder: true);
    }

    [Fact]
    [Trait("AC", "US-9/S1")]
    public void Model_RoleSeed_NormalizedNamesMatchTheLookupNormalizer()
    {
        var role = DesignModel.FindEntityType(typeof(AppRole)).ShouldNotBeNull();

        foreach (var row in role.GetSeedData())
        {
            ((string)row[nameof(AppRole.NormalizedName)]!).ShouldBe(((string)row[nameof(AppRole.Name)]!).ToUpperInvariant());
        }
    }

    [Fact]
    [Trait("AC", "NFR-Data")]
    public void Model_PrimaryKeys_AreGeneratedAsSequentialGuids()
    {
        foreach (var type in new[] { typeof(AppUser), typeof(AppRole), typeof(RefreshSession), typeof(RefreshToken) })
        {
            var entity = _context.Model.FindEntityType(type).ShouldNotBeNull();
            var key = entity.FindPrimaryKey().ShouldNotBeNull().Properties.ShouldHaveSingleItem();

            key.ClrType.ShouldBe(typeof(Guid));
            key.ValueGenerated.ShouldBe(ValueGenerated.OnAdd);
            _context.GetService<IValueGeneratorSelector>().TrySelect(key, entity, out var generator).ShouldBeTrue();
            generator.ShouldBeOfType<SequentialGuidValueGenerator>();
            generator.GeneratesTemporaryValues.ShouldBeFalse();
        }
    }

    [Fact]
    [Trait("AC", "NFR-Data")]
    public void Model_UserOwnedRows_CascadeFromUsers()
    {
        var user = _context.Model.FindEntityType(typeof(AppUser)).ShouldNotBeNull();

        var dependents = user.GetReferencingForeignKeys().ToList();

        dependents.ShouldNotBeEmpty();
        dependents.ShouldAllBe(foreignKey => foreignKey.DeleteBehavior == DeleteBehavior.Cascade);
    }

    [Fact]
    [Trait("AC", "US-8/S7")]
    public void Model_RefreshToken_StoresOnlyAUniqueFixedLengthHashNeverTheTokenValue()
    {
        var token = DesignModel.FindEntityType(typeof(RefreshToken)).ShouldNotBeNull();

        token.GetProperties().Select(property => property.Name).ShouldBe(
            [nameof(RefreshToken.Id), nameof(RefreshToken.SessionId), nameof(RefreshToken.TokenHash), nameof(RefreshToken.CreatedAt), nameof(RefreshToken.ConsumedAt)],
            ignoreOrder: true);

        var hash = token.FindProperty(nameof(RefreshToken.TokenHash)).ShouldNotBeNull();
        hash.GetColumnType().ShouldBe("binary(32)");
        hash.IsNullable.ShouldBeFalse();
        token.GetIndexes().ShouldContain(index => index.IsUnique && index.Properties.Single().Name == nameof(RefreshToken.TokenHash));
    }

    [Fact]
    [Trait("AC", "US-8/S3")]
    public void Model_RefreshSession_HasRevocationReasonAsTinyintAndAnIndexForTheSessionCap()
    {
        var session = DesignModel.FindEntityType(typeof(RefreshSession)).ShouldNotBeNull();

        session.FindProperty(nameof(RefreshSession.RevocationReason)).ShouldNotBeNull().GetColumnType().ShouldBe("tinyint");
        session.GetIndexes().ShouldContain(index =>
            index.Properties.Select(property => property.Name).SequenceEqual(new[] { nameof(RefreshSession.UserId), nameof(RefreshSession.ExpiresAt) }));
    }

    [Fact]
    [Trait("AC", "NFR-Data")]
    public void Model_RefreshTokens_CascadeFromTheirSession()
    {
        var session = _context.Model.FindEntityType(typeof(RefreshSession)).ShouldNotBeNull();

        session.GetReferencingForeignKeys().ShouldHaveSingleItem().DeleteBehavior.ShouldBe(DeleteBehavior.Cascade);
    }

    [Fact]
    [Trait("AC", "US-2/S2")]
    public void Migrations_InitialMigration_MatchesTheModel()
    {
        _context.Database.HasPendingModelChanges().ShouldBeFalse();
        _context.Database.GetMigrations().ShouldHaveSingleItem().ShouldEndWith("_InitialAuthSchema");
    }
}
