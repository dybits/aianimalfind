using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Main.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddReportingViewsAuditTriggerAndMasking : Migration
    {
        // Database objects that EF Core cannot model, so they are plain SQL. Every statement is one call: CREATE VIEW and
        // CREATE TRIGGER must be alone in their batch. The texts contain no empty lines (db/generate-ddl.ps1 splits on them).

        // Active listings exactly as the public site shows them: no exact location, chip number or author.
        private const string PublicListingsView = """
            CREATE VIEW [main].[vw_PublicListings] AS
            SELECT l.[Id],
                   CASE l.[Type] WHEN 1 THEN N'Lost' WHEN 2 THEN N'Found' END AS [Type],
                   CASE l.[Species] WHEN 1 THEN N'Dog' WHEN 2 THEN N'Cat' WHEN 3 THEN N'Bird' WHEN 4 THEN N'Other' END AS [Species],
                   l.[Title], l.[AreaText],
                   l.[PublicLocation].Lat AS [PublicLatitude], l.[PublicLocation].Long AS [PublicLongitude],
                   l.[OccurredOn], l.[Breed], l.[Colour],
                   CASE l.[Size] WHEN 1 THEN N'Small' WHEN 2 THEN N'Medium' WHEN 3 THEN N'Large' END AS [Size],
                   l.[SightingOnly],
                   CASE l.[WhereNow] WHEN 1 THEN N'With the finder' WHEN 2 THEN N'Shelter' WHEN 3 THEN N'Vet clinic' END AS [WhereNow],
                   l.[WhereNowName],
                   (SELECT COUNT(*) FROM [main].[ListingPhotos] p WHERE p.[ListingId] = l.[Id]) AS [PhotoCount],
                   l.[CreatedAt]
            FROM [main].[Listings] l
            WHERE l.[Status] = 1 AND l.[IsDeleted] = 0;
            """;

        // The moderation queue: one row per listing with unresolved reports, oldest first by HoursWaiting.
        private const string OpenReportsView = """
            CREATE VIEW [main].[vw_OpenReports] AS
            SELECT l.[Id] AS [ListingId], l.[Title],
                   CASE l.[Status] WHEN 1 THEN N'Active' WHEN 2 THEN N'Closed' WHEN 3 THEN N'Removed' END AS [ListingStatus],
                   COUNT(*) AS [OpenReports],
                   MIN(r.[CreatedAt]) AS [OldestReportAt],
                   DATEDIFF(hour, MIN(r.[CreatedAt]), SYSDATETIMEOFFSET()) AS [HoursWaiting],
                   CAST(CASE WHEN DATEDIFF(hour, MIN(r.[CreatedAt]), SYSDATETIMEOFFSET()) >= 24 THEN 1 ELSE 0 END AS bit) AS [Overdue]
            FROM [main].[ListingReports] r
            JOIN [main].[Listings] l ON l.[Id] = r.[ListingId]
            WHERE r.[ResolvedAt] IS NULL
            GROUP BY l.[Id], l.[Title], l.[Status];
            """;

        // KPI K5 (reports handled within 24 hours), per month of the report.
        private const string ReportHandlingView = """
            CREATE VIEW [main].[vw_ReportHandlingByMonth] AS
            SELECT DATEFROMPARTS(YEAR(r.[CreatedAt]), MONTH(r.[CreatedAt]), 1) AS [Month],
                   COUNT(*) AS [Reports],
                   COUNT(r.[ResolvedAt]) AS [Resolved],
                   SUM(CASE WHEN r.[ResolvedAt] IS NOT NULL AND DATEDIFF(minute, r.[CreatedAt], r.[ResolvedAt]) <= 1440 THEN 1 ELSE 0 END) AS [ResolvedWithin24Hours],
                   CAST(100.0 * SUM(CASE WHEN r.[ResolvedAt] IS NOT NULL AND DATEDIFF(minute, r.[CreatedAt], r.[ResolvedAt]) <= 1440 THEN 1 ELSE 0 END) / COUNT(*) AS decimal(5, 1)) AS [PercentWithin24Hours]
            FROM [main].[ListingReports] r
            GROUP BY DATEFROMPARTS(YEAR(r.[CreatedAt]), MONTH(r.[CreatedAt]), 1);
            """;

        // How contact requests end and how long an answer takes.
        private const string ContactRequestOutcomesView = """
            CREATE VIEW [main].[vw_ContactRequestOutcomes] AS
            SELECT CASE c.[Status] WHEN 1 THEN N'Open' WHEN 2 THEN N'Accepted' WHEN 3 THEN N'Declined' WHEN 4 THEN N'Expired' WHEN 5 THEN N'Cancelled' END AS [Status],
                   COUNT(*) AS [Requests],
                   AVG(CAST(DATEDIFF(minute, c.[CreatedAt], c.[ClosedAt]) AS decimal(18, 2))) / 60 AS [AverageHoursToClose]
            FROM [main].[ContactRequests] c
            GROUP BY c.[Status];
            """;

        // The audit trail is append-only for everyone, administrators included: no delete, and the only update is clearing
        // ActorEmail (account erasure, FEAT-010). The trigger fires for UPDATE and DELETE only, so inserts are untouched.
        private const string AppendOnlyTrigger = """
            CREATE TRIGGER [main].[TR_ModerationActions_AppendOnly] ON [main].[ModerationActions]
            AFTER UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM inserted)
                BEGIN
                    IF EXISTS (SELECT 1 FROM deleted)
                        THROW 51001, 'main.ModerationActions is an append-only audit trail: rows cannot be deleted.', 1;
                    RETURN;
                END;
                IF (SELECT COUNT(*) FROM inserted i JOIN deleted d ON d.[Id] = i.[Id]) <> (SELECT COUNT(*) FROM deleted)
                   OR EXISTS (
                        SELECT 1
                        FROM inserted i
                        JOIN deleted d ON d.[Id] = i.[Id]
                        WHERE i.[ListingId] <> d.[ListingId]
                           OR i.[ActorUserId] <> d.[ActorUserId]
                           OR i.[Action] <> d.[Action]
                           OR i.[Reason] <> d.[Reason]
                           OR i.[OccurredAt] <> d.[OccurredAt]
                           OR i.[ActiveLimitApplied] <> d.[ActiveLimitApplied]
                           OR ISNULL(i.[ResultingStatus], 0) <> ISNULL(d.[ResultingStatus], 0)
                           OR i.[ActorEmail] IS NOT NULL AND (d.[ActorEmail] IS NULL OR i.[ActorEmail] <> d.[ActorEmail]))
                    THROW 51002, 'main.ModerationActions is an append-only audit trail: only ActorEmail can be cleared.', 1;
            END;
            """;

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(PublicListingsView);
            migrationBuilder.Sql(OpenReportsView);
            migrationBuilder.Sql(ReportHandlingView);
            migrationBuilder.Sql(ContactRequestOutcomesView);
            migrationBuilder.Sql(AppendOnlyTrigger);

            // Dynamic data masking: a principal without the UNMASK permission reads masked values. The service role gets UNMASK
            // in db/security/main-roles.sql; a database owner always reads the real values.
            migrationBuilder.Sql("ALTER TABLE [main].[Authors] ALTER COLUMN [Email] ADD MASKED WITH (FUNCTION = 'email()');");
            migrationBuilder.Sql("ALTER TABLE [main].[ModerationActions] ALTER COLUMN [ActorEmail] ADD MASKED WITH (FUNCTION = 'email()');");
            migrationBuilder.Sql("ALTER TABLE [main].[Listings] ALTER COLUMN [ChipNumber] ADD MASKED WITH (FUNCTION = 'partial(0, \"***********\", 4)');");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("ALTER TABLE [main].[Listings] ALTER COLUMN [ChipNumber] DROP MASKED;");
            migrationBuilder.Sql("ALTER TABLE [main].[ModerationActions] ALTER COLUMN [ActorEmail] DROP MASKED;");
            migrationBuilder.Sql("ALTER TABLE [main].[Authors] ALTER COLUMN [Email] DROP MASKED;");

            migrationBuilder.Sql("DROP TRIGGER [main].[TR_ModerationActions_AppendOnly];");
            migrationBuilder.Sql("DROP VIEW [main].[vw_ContactRequestOutcomes];");
            migrationBuilder.Sql("DROP VIEW [main].[vw_ReportHandlingByMonth];");
            migrationBuilder.Sql("DROP VIEW [main].[vw_OpenReports];");
            migrationBuilder.Sql("DROP VIEW [main].[vw_PublicListings];");
        }
    }
}
