using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Main.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ListingReportsAndModeration : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ListingReports",
                schema: "main",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ListingId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ReporterId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Reason = table.Column<byte>(type: "tinyint", nullable: false),
                    Comment = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    ResolvedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    Resolution = table.Column<byte>(type: "tinyint", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ListingReports", x => x.Id);
                    table.CheckConstraint("CK_ListingReports_Reason", "[Reason] IN (1, 2, 3, 4)");
                    table.CheckConstraint("CK_ListingReports_Resolution", "[Resolution] IS NULL OR [Resolution] IN (1, 2, 3)");
                    table.CheckConstraint("CK_ListingReports_Resolved", "([ResolvedAt] IS NULL AND [Resolution] IS NULL) OR ([ResolvedAt] IS NOT NULL AND [Resolution] IS NOT NULL)");
                    table.ForeignKey(
                        name: "FK_ListingReports_Authors_ReporterId",
                        column: x => x.ReporterId,
                        principalSchema: "main",
                        principalTable: "Authors",
                        principalColumn: "UserId");
                    table.ForeignKey(
                        name: "FK_ListingReports_Listings_ListingId",
                        column: x => x.ListingId,
                        principalSchema: "main",
                        principalTable: "Listings",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "ModerationActions",
                schema: "main",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ListingId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ActorUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ActorEmail = table.Column<string>(type: "nvarchar(254)", maxLength: 254, nullable: false),
                    Action = table.Column<byte>(type: "tinyint", nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    OccurredAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ModerationActions", x => x.Id);
                    table.CheckConstraint("CK_ModerationActions_Action", "[Action] IN (1, 2, 3)");
                    table.ForeignKey(
                        name: "FK_ModerationActions_Listings_ListingId",
                        column: x => x.ListingId,
                        principalSchema: "main",
                        principalTable: "Listings",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_ListingReports_Open",
                schema: "main",
                table: "ListingReports",
                column: "ListingId",
                filter: "[ResolvedAt] IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_ListingReports_ReporterId_CreatedAt",
                schema: "main",
                table: "ListingReports",
                columns: new[] { "ReporterId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "UX_ListingReports_ListingId_ReporterId",
                schema: "main",
                table: "ListingReports",
                columns: new[] { "ListingId", "ReporterId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ModerationActions_ListingId_OccurredAt",
                schema: "main",
                table: "ModerationActions",
                columns: new[] { "ListingId", "OccurredAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ListingReports",
                schema: "main");

            migrationBuilder.DropTable(
                name: "ModerationActions",
                schema: "main");
        }
    }
}
