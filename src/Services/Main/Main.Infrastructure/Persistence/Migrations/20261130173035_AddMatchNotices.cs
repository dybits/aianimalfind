using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Main.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddMatchNotices : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "MatchNoticeId",
                schema: "main",
                table: "EmailOutbox",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "AiMatchEmails",
                schema: "main",
                table: "Authors",
                type: "bit",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "AiMatchEmailsChangedAt",
                schema: "main",
                table: "Authors",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "EmailVerified",
                schema: "main",
                table: "Authors",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "MatchNoticeCursor",
                schema: "main",
                columns: table => new
                {
                    Id = table.Column<byte>(type: "tinyint", nullable: false),
                    ResultsWatermark = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    BaselineAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MatchNoticeCursor", x => x.Id);
                    table.CheckConstraint("CK_MatchNoticeCursor_Single", "[Id] = 1");
                });

            migrationBuilder.CreateTable(
                name: "MatchNotices",
                schema: "main",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ListingId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CounterpartListingId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RecipientUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Source = table.Column<byte>(type: "tinyint", nullable: false),
                    State = table.Column<byte>(type: "tinyint", nullable: false),
                    SkipReason = table.Column<byte>(type: "tinyint", nullable: true),
                    ScorePercent = table.Column<short>(type: "smallint", nullable: true),
                    DetectedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    QueuedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    DecidedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MatchNotices", x => x.Id);
                    table.CheckConstraint("CK_MatchNotices_DifferentListings", "[ListingId] <> [CounterpartListingId]");
                    table.CheckConstraint("CK_MatchNotices_QueuedAt", "([State] = 2 AND [QueuedAt] IS NOT NULL) OR ([State] <> 2 AND [QueuedAt] IS NULL)");
                    table.CheckConstraint("CK_MatchNotices_ScorePercent", "[ScorePercent] IS NULL OR [ScorePercent] BETWEEN 0 AND 100");
                    table.CheckConstraint("CK_MatchNotices_SkipReason", "([State] = 3 AND [SkipReason] IS NOT NULL) OR ([State] <> 3 AND [SkipReason] IS NULL)");
                    table.CheckConstraint("CK_MatchNotices_Source", "[Source] IN (1, 2)");
                    table.CheckConstraint("CK_MatchNotices_State", "[State] IN (1, 2, 3)");
                    table.ForeignKey(
                        name: "FK_MatchNotices_Listings_CounterpartListingId",
                        column: x => x.CounterpartListingId,
                        principalSchema: "main",
                        principalTable: "Listings",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_MatchNotices_Listings_ListingId",
                        column: x => x.ListingId,
                        principalSchema: "main",
                        principalTable: "Listings",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_EmailOutbox_MatchNoticeId",
                schema: "main",
                table: "EmailOutbox",
                column: "MatchNoticeId");

            migrationBuilder.CreateIndex(
                name: "UX_EmailOutbox_MatchDedup",
                schema: "main",
                table: "EmailOutbox",
                columns: new[] { "Kind", "MatchNoticeId", "RecipientUserId" },
                unique: true,
                filter: "[MatchNoticeId] IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "CK_EmailOutbox_KindRefs",
                schema: "main",
                table: "EmailOutbox",
                sql: "([Kind] IN (50, 51) AND [MatchNoticeId] IS NOT NULL AND [ContactRequestId] IS NULL AND [CounterpartUserId] IS NULL) OR ([Kind] NOT IN (50, 51) AND [MatchNoticeId] IS NULL)");

            migrationBuilder.CreateIndex(
                name: "IX_MatchNotices_CounterpartListingId",
                schema: "main",
                table: "MatchNotices",
                column: "CounterpartListingId");

            migrationBuilder.CreateIndex(
                name: "IX_MatchNotices_Pending",
                schema: "main",
                table: "MatchNotices",
                columns: new[] { "RecipientUserId", "Source", "DetectedAt" },
                filter: "[State] = 1");

            migrationBuilder.CreateIndex(
                name: "IX_MatchNotices_Queued",
                schema: "main",
                table: "MatchNotices",
                columns: new[] { "RecipientUserId", "Source", "QueuedAt" },
                filter: "[State] = 2");

            migrationBuilder.CreateIndex(
                name: "UX_MatchNotices_Listing_Counterpart_Source",
                schema: "main",
                table: "MatchNotices",
                columns: new[] { "ListingId", "CounterpartListingId", "Source" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_EmailOutbox_MatchNotices_MatchNoticeId",
                schema: "main",
                table: "EmailOutbox",
                column: "MatchNoticeId",
                principalSchema: "main",
                principalTable: "MatchNotices",
                principalColumn: "Id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_EmailOutbox_MatchNotices_MatchNoticeId",
                schema: "main",
                table: "EmailOutbox");

            migrationBuilder.DropTable(
                name: "MatchNoticeCursor",
                schema: "main");

            migrationBuilder.DropTable(
                name: "MatchNotices",
                schema: "main");

            migrationBuilder.DropIndex(
                name: "IX_EmailOutbox_MatchNoticeId",
                schema: "main",
                table: "EmailOutbox");

            migrationBuilder.DropIndex(
                name: "UX_EmailOutbox_MatchDedup",
                schema: "main",
                table: "EmailOutbox");

            migrationBuilder.DropCheckConstraint(
                name: "CK_EmailOutbox_KindRefs",
                schema: "main",
                table: "EmailOutbox");

            migrationBuilder.DropColumn(
                name: "MatchNoticeId",
                schema: "main",
                table: "EmailOutbox");

            migrationBuilder.DropColumn(
                name: "AiMatchEmails",
                schema: "main",
                table: "Authors");

            migrationBuilder.DropColumn(
                name: "AiMatchEmailsChangedAt",
                schema: "main",
                table: "Authors");

            migrationBuilder.DropColumn(
                name: "EmailVerified",
                schema: "main",
                table: "Authors");
        }
    }
}
