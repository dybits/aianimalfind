using Auth.Infrastructure.Persistence.Migrations;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace Auth.UnitTests.Persistence;

/// <summary>
/// The operations of the <c>AddReportingViewsAndEmailMasking</c> migration, read without a database: the masks on every column that
/// holds an e-mail address and two reporting views.
/// </summary>
public sealed class AddReportingViewsAndEmailMaskingMigrationTests
{
    private const string CreateEmailIndex =
        "CREATE UNIQUE INDEX [UX_Users_NormalizedEmail] ON [auth].[Users] ([NormalizedEmail]) WHERE [NormalizedEmail] IS NOT NULL;";

    private const string CreateUserNameIndex =
        "CREATE UNIQUE INDEX [UserNameIndex] ON [auth].[Users] ([NormalizedUserName]) WHERE [NormalizedUserName] IS NOT NULL;";

    private readonly AddReportingViewsAndEmailMasking _migration = new();

    private List<string> Up => [.. _migration.UpOperations.Select(operation => operation.ShouldBeOfType<SqlOperation>().Sql)];

    private List<string> Down => [.. _migration.DownOperations.Select(operation => operation.ShouldBeOfType<SqlOperation>().Sql)];

    [Theory]
    [Trait("AC", "FEAT-010/NFR-Security")]
    [InlineData("Users", "Email")]
    [InlineData("Users", "NormalizedEmail")]
    [InlineData("Users", "UserName")]
    [InlineData("Users", "NormalizedUserName")]
    [InlineData("DeletionConfirmations", "Email")]
    public void Up_MasksEveryColumnThatHoldsAnEmail_AndDownRemovesTheMask(string table, string column)
    {
        Up.ShouldContain($"ALTER TABLE [auth].[{table}] ALTER COLUMN [{column}] ADD MASKED WITH (FUNCTION = 'email()');");
        Down.ShouldContain($"ALTER TABLE [auth].[{table}] ALTER COLUMN [{column}] DROP MASKED;");
    }

    [Fact]
    [Trait("AC", "FEAT-010/NFR-Security")]
    public void Up_DropsTheUniqueIndexesBeforeMasking_AndRecreatesThemUnchanged()
    {
        var up = Up;
        var firstMask = up.FindIndex(sql => sql.Contains("ADD MASKED", StringComparison.Ordinal));
        var lastUserMask = up.FindLastIndex(sql => sql.Contains("[auth].[Users] ALTER COLUMN", StringComparison.Ordinal));

        up.IndexOf("DROP INDEX [UX_Users_NormalizedEmail] ON [auth].[Users];").ShouldBeInRange(0, firstMask - 1);
        up.IndexOf("DROP INDEX [UserNameIndex] ON [auth].[Users];").ShouldBeInRange(0, firstMask - 1);
        up.IndexOf(CreateEmailIndex).ShouldBeGreaterThan(lastUserMask);
        up.IndexOf(CreateUserNameIndex).ShouldBeGreaterThan(lastUserMask);
    }

    [Fact]
    [Trait("AC", "FEAT-010/NFR-Security")]
    public void Down_LeavesBothUniqueIndexesInPlace()
    {
        var down = Down;

        down.IndexOf(CreateEmailIndex).ShouldBeGreaterThan(down.IndexOf("DROP INDEX [UX_Users_NormalizedEmail] ON [auth].[Users];"));
        down.IndexOf(CreateUserNameIndex).ShouldBeGreaterThan(down.IndexOf("DROP INDEX [UserNameIndex] ON [auth].[Users];"));
        down.FindLastIndex(sql => sql.Contains("DROP MASKED", StringComparison.Ordinal)).ShouldBeLessThan(down.IndexOf(CreateEmailIndex));
    }

    [Theory]
    [Trait("AC", "FEAT-010/NFR-Security")]
    [InlineData("vw_UserDirectory")]
    [InlineData("vw_AccountDeletions")]
    public void Up_CreatesEachView_AndDownDropsIt(string view)
    {
        Up.Count(sql => sql.StartsWith($"CREATE VIEW [auth].[{view}] AS", StringComparison.Ordinal)).ShouldBe(1);
        Down.ShouldContain($"DROP VIEW [auth].[{view}];");
    }

    [Fact]
    [Trait("AC", "FEAT-010/NFR-Security")]
    public void UserDirectoryView_NeverSelectsAHashOrAStamp()
    {
        var view = Up.Single(sql => sql.Contains("[vw_UserDirectory]", StringComparison.Ordinal));

        view.ShouldContain("CASE WHEN u.[PasswordHash] IS NULL THEN 0 ELSE 1 END");
        view.ShouldNotContain("u.[PasswordHash],");
        view.ShouldNotContain("SecurityStamp");
        view.ShouldNotContain("TokenHash");
        view.ShouldNotContain("ProviderKey");
    }

    [Fact]
    [Trait("AC", "FEAT-010/NFR-Security")]
    public void Up_AndDown_HaveOneStatementPerOperation_WithoutEmptyLines()
    {
        // CREATE VIEW must be alone in a batch, and db/generate-ddl.ps1 starts a new batch at every empty line.
        Up.Count.ShouldBe(11);
        Down.Count.ShouldBe(11);

        foreach (var sql in Up.Concat(Down))
        {
            sql.ReplaceLineEndings("\n").ShouldNotContain("\n\n");
        }
    }

    [Fact]
    [Trait("AC", "FEAT-010/NFR-Security")]
    public void Migration_Id_ComesAfterTheEmailVerificationMigration()
    {
        var attribute = (MigrationAttribute)Attribute.GetCustomAttribute(typeof(AddReportingViewsAndEmailMasking), typeof(MigrationAttribute))!;
        var previous = (MigrationAttribute)Attribute.GetCustomAttribute(typeof(AddEmailVerificationTokens), typeof(MigrationAttribute))!;

        attribute.Id.ShouldEndWith("_AddReportingViewsAndEmailMasking");
        string.CompareOrdinal(attribute.Id, previous.Id).ShouldBeGreaterThan(0);
    }
}
