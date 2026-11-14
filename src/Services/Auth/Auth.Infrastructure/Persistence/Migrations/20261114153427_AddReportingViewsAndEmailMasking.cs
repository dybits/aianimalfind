using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Auth.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddReportingViewsAndEmailMasking : Migration
    {
        // Database objects that EF Core cannot model, so they are plain SQL. Every statement is one call: CREATE VIEW must be
        // alone in its batch. The texts contain no empty lines (db/generate-ddl.ps1 splits on them).

        // One row per account for support: sign-in methods, roles and sessions, never a hash. Email is a masked column, so a
        // reader without UNMASK sees it masked through the view as well.
        private const string UserDirectoryView = """
            CREATE VIEW [auth].[vw_UserDirectory] AS
            SELECT u.[Id] AS [UserId],
                   u.[Email],
                   u.[EmailConfirmed], u.[CreatedAt],
                   CAST(CASE WHEN u.[PasswordHash] IS NULL THEN 0 ELSE 1 END AS bit) AS [HasPassword],
                   CAST(CASE WHEN EXISTS (SELECT 1 FROM [auth].[UserLogins] l WHERE l.[UserId] = u.[Id] AND l.[LoginProvider] = N'Google') THEN 1 ELSE 0 END AS bit) AS [HasGoogleLogin],
                   CAST(CASE WHEN u.[LockoutEnd] > SYSDATETIMEOFFSET() THEN 1 ELSE 0 END AS bit) AS [IsLockedOut],
                   (SELECT STRING_AGG(r.[Name], N', ') WITHIN GROUP (ORDER BY r.[Name])
                    FROM [auth].[UserRoles] ur JOIN [auth].[Roles] r ON r.[Id] = ur.[RoleId] WHERE ur.[UserId] = u.[Id]) AS [Roles],
                   (SELECT COUNT(*) FROM [auth].[RefreshSessions] s
                    WHERE s.[UserId] = u.[Id] AND s.[RevokedAt] IS NULL AND s.[ExpiresAt] > SYSDATETIMEOFFSET()) AS [ActiveSessions]
            FROM [auth].[Users] u;
            """;

        // Account deletions against the 30-day promise: pending or completed, and how long each took.
        private const string AccountDeletionsView = """
            CREATE VIEW [auth].[vw_AccountDeletions] AS
            SELECT e.[UserId], e.[RequestedAt], e.[MainErasedAt],
                   CASE WHEN e.[MainErasedAt] IS NULL THEN N'Pending' ELSE N'Completed' END AS [State],
                   DATEDIFF(day, e.[RequestedAt], ISNULL(e.[MainErasedAt], SYSDATETIMEOFFSET())) AS [DaysTaken],
                   CAST(CASE WHEN DATEDIFF(day, e.[RequestedAt], ISNULL(e.[MainErasedAt], SYSDATETIMEOFFSET())) > 30 THEN 1 ELSE 0 END AS bit) AS [Over30Days],
                   e.[Attempts],
                   CAST(CASE WHEN EXISTS (SELECT 1 FROM [auth].[DeletionConfirmations] c WHERE c.[UserId] = e.[UserId]) THEN 1 ELSE 0 END AS bit) AS [ConfirmationMailPending]
            FROM [auth].[UserErasures] e;
            """;

        private const string DropEmailIndex = "DROP INDEX [UX_Users_NormalizedEmail] ON [auth].[Users];";

        private const string DropUserNameIndex = "DROP INDEX [UserNameIndex] ON [auth].[Users];";

        private const string CreateEmailIndex =
            "CREATE UNIQUE INDEX [UX_Users_NormalizedEmail] ON [auth].[Users] ([NormalizedEmail]) WHERE [NormalizedEmail] IS NOT NULL;";

        private const string CreateUserNameIndex =
            "CREATE UNIQUE INDEX [UserNameIndex] ON [auth].[Users] ([NormalizedUserName]) WHERE [NormalizedUserName] IS NOT NULL;";

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Dynamic data masking: a principal without the UNMASK permission reads masked values. The service role gets UNMASK
            // in db/security/auth-roles.sql; a database owner always reads the real values. All four user-name columns hold the
            // e-mail address, so all four are masked. SQL Server refuses to alter a column that a filtered index names in its
            // filter, so the two unique indexes are dropped and created again unchanged around the change.
            migrationBuilder.Sql(DropEmailIndex);
            migrationBuilder.Sql(DropUserNameIndex);
            migrationBuilder.Sql("ALTER TABLE [auth].[Users] ALTER COLUMN [Email] ADD MASKED WITH (FUNCTION = 'email()');");
            migrationBuilder.Sql("ALTER TABLE [auth].[Users] ALTER COLUMN [NormalizedEmail] ADD MASKED WITH (FUNCTION = 'email()');");
            migrationBuilder.Sql("ALTER TABLE [auth].[Users] ALTER COLUMN [UserName] ADD MASKED WITH (FUNCTION = 'email()');");
            migrationBuilder.Sql("ALTER TABLE [auth].[Users] ALTER COLUMN [NormalizedUserName] ADD MASKED WITH (FUNCTION = 'email()');");
            migrationBuilder.Sql(CreateEmailIndex);
            migrationBuilder.Sql(CreateUserNameIndex);
            migrationBuilder.Sql("ALTER TABLE [auth].[DeletionConfirmations] ALTER COLUMN [Email] ADD MASKED WITH (FUNCTION = 'email()');");

            migrationBuilder.Sql(UserDirectoryView);
            migrationBuilder.Sql(AccountDeletionsView);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP VIEW [auth].[vw_AccountDeletions];");
            migrationBuilder.Sql("DROP VIEW [auth].[vw_UserDirectory];");

            migrationBuilder.Sql("ALTER TABLE [auth].[DeletionConfirmations] ALTER COLUMN [Email] DROP MASKED;");
            migrationBuilder.Sql(DropEmailIndex);
            migrationBuilder.Sql(DropUserNameIndex);
            migrationBuilder.Sql("ALTER TABLE [auth].[Users] ALTER COLUMN [NormalizedUserName] DROP MASKED;");
            migrationBuilder.Sql("ALTER TABLE [auth].[Users] ALTER COLUMN [UserName] DROP MASKED;");
            migrationBuilder.Sql("ALTER TABLE [auth].[Users] ALTER COLUMN [NormalizedEmail] DROP MASKED;");
            migrationBuilder.Sql("ALTER TABLE [auth].[Users] ALTER COLUMN [Email] DROP MASKED;");
            migrationBuilder.Sql(CreateEmailIndex);
            migrationBuilder.Sql(CreateUserNameIndex);
        }
    }
}
