using Auth.Infrastructure.Google;
using Auth.Infrastructure.Identity;
using Auth.Infrastructure.Persistence;
using Auth.Infrastructure.Tokens;
using Microsoft.AspNetCore.Identity;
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
            ["DeletionConfirmations", "EmailSendLog", "EmailVerificationTokens", "GoogleSignInRedemptions", "RefreshSessions", "RefreshTokens", "RoleClaims", "Roles", "UnverifiedRemovalState", "UserClaims", "UserErasures", "UserLogins", "UserRoles", "Users", "UserTokens"],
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
    [Trait("AC", "FEAT-003/US-5/S6")]
    public void Model_User_RecordsTheGoogleEmailAuthorityAsARequiredBit()
    {
        var property = DesignModel.FindEntityType(typeof(AppUser)).ShouldNotBeNull().FindProperty(nameof(AppUser.GoogleEmailAuthoritative)).ShouldNotBeNull();

        property.IsNullable.ShouldBeFalse();
        property.GetColumnType().ShouldBe("bit");
        new AppUser().GoogleEmailAuthoritative.ShouldBeFalse();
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
    [Trait("AC", "FEAT-003/US-3/S2")]
    public void Model_RefreshSession_StampHashIsRequiredBinary32WithoutADefault()
    {
        var hash = DesignModel.FindEntityType(typeof(RefreshSession)).ShouldNotBeNull().FindProperty(nameof(RefreshSession.StampHash)).ShouldNotBeNull();

        hash.GetColumnType().ShouldBe("binary(32)");
        hash.IsNullable.ShouldBeFalse();
        hash.GetDefaultValue().ShouldBeNull();
        hash.GetDefaultValueSql().ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-003/BR-2")]
    public void Model_UserLogins_HaveAUniqueIndexOnUserAndProviderBesidesTheProviderKeyPrimaryKey()
    {
        var login = DesignModel.FindEntityType(typeof(IdentityUserLogin<Guid>)).ShouldNotBeNull();

        var index = login.GetIndexes().Single(candidate => candidate.GetDatabaseName() == "UX_UserLogins_UserId_LoginProvider");
        index.IsUnique.ShouldBeTrue();
        index.Properties.Select(property => property.Name).ShouldBe([nameof(IdentityUserLogin<Guid>.UserId), nameof(IdentityUserLogin<Guid>.LoginProvider)]);
        login.FindPrimaryKey().ShouldNotBeNull().Properties.Select(property => property.Name)
            .ShouldBe([nameof(IdentityUserLogin<Guid>.LoginProvider), nameof(IdentityUserLogin<Guid>.ProviderKey)]);
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-2/S1")]
    public void Model_GoogleSignInRedemptions_HaveTheHashAsPrimaryKeyAndAnExpiryIndexInSchemaAuth()
    {
        var redemption = DesignModel.FindEntityType(typeof(GoogleSignInRedemption)).ShouldNotBeNull();

        redemption.GetTableName().ShouldBe("GoogleSignInRedemptions");
        redemption.GetSchema().ShouldBe("auth");
        redemption.GetProperties().Select(property => property.Name).ShouldBe(
            [nameof(GoogleSignInRedemption.Nonce), nameof(GoogleSignInRedemption.RedeemedAt), nameof(GoogleSignInRedemption.ExpiresAt)],
            ignoreOrder: true);

        var key = redemption.FindPrimaryKey().ShouldNotBeNull().Properties.ShouldHaveSingleItem();
        key.Name.ShouldBe(nameof(GoogleSignInRedemption.Nonce));
        key.GetColumnType().ShouldBe("binary(32)");
        key.ValueGenerated.ShouldBe(ValueGenerated.Never);

        redemption.GetProperties().ShouldAllBe(property => !property.IsNullable);
        var expiry = redemption.GetIndexes().ShouldHaveSingleItem();
        expiry.GetDatabaseName().ShouldBe("IX_GoogleSignInRedemptions_ExpiresAt");
        expiry.IsUnique.ShouldBeFalse();
        expiry.Properties.ShouldHaveSingleItem().Name.ShouldBe(nameof(GoogleSignInRedemption.ExpiresAt));
    }

    [Fact]
    [Trait("AC", "FEAT-003/US-1/S4")]
    public void RevocationReason_Values_AreStableBecauseTheyAreStoredAsTinyint()
    {
        ((byte)RevocationReason.Logout).ShouldBe((byte)1);
        ((byte)RevocationReason.ReuseDetected).ShouldBe((byte)2);
        ((byte)RevocationReason.SessionLimit).ShouldBe((byte)3);
        ((byte)RevocationReason.GoogleLinked).ShouldBe((byte)4);
        ((byte)RevocationReason.SecurityStampChanged).ShouldBe((byte)6);
    }

    [Fact]
    [Trait("AC", "US-2/S2")]
    [Trait("AC", "FEAT-003/US-3/S2")]
    public void Migrations_AllMigrations_MatchTheModel()
    {
        _context.Database.HasPendingModelChanges().ShouldBeFalse();
        _context.Database.GetMigrations().ToList().Count.ShouldBe(9);
        _context.Database.GetMigrations().First().ShouldEndWith("_InitialAuthSchema");
        _context.Database.GetMigrations().Skip(1).First().ShouldEndWith("_GoogleSignInAndSessionStamp");
        _context.Database.GetMigrations().Skip(2).First().ShouldEndWith("_RecordGoogleEmailAuthority");
        _context.Database.GetMigrations().Skip(5).First().ShouldEndWith("_AddEmailVerificationTokens");
        _context.Database.GetMigrations().Last().ShouldEndWith("_AddUnverifiedRemoval");
        _context.Database.GetMigrations().SkipLast(1).Last().ShouldEndWith("_AddEmailSendLog");
        _context.Database.GetMigrations().Skip(6).First().ShouldEndWith("_AddReportingViewsAndEmailMasking");
    }
}
