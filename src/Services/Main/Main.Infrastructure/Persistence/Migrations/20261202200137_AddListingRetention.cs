using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Main.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddListingRetention : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_ListingReports_Resolution",
                schema: "main",
                table: "ListingReports");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "RetentionDueAt",
                schema: "main",
                table: "Listings",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "RetentionNoticeAt",
                schema: "main",
                table: "Listings",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "ListingCreations",
                schema: "main",
                columns: table => new
                {
                    ListingId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AuthorId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ListingCreations", x => x.ListingId);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Listings_PurgeQueue",
                schema: "main",
                table: "Listings",
                column: "DeletedAt",
                filter: "[IsDeleted] = 1");

            migrationBuilder.CreateIndex(
                name: "IX_Listings_RetentionDue",
                schema: "main",
                table: "Listings",
                column: "RetentionDueAt",
                filter: "[Status] = 2 AND [IsDeleted] = 0 AND [RetentionDueAt] IS NOT NULL")
                .Annotation("SqlServer:Include", new[] { "AuthorId", "RetentionNoticeAt" });

            migrationBuilder.AddCheckConstraint(
                name: "CK_Listings_RetentionNotice",
                schema: "main",
                table: "Listings",
                sql: "[RetentionNoticeAt] IS NULL OR [RetentionDueAt] IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "CK_ListingReports_Resolution",
                schema: "main",
                table: "ListingReports",
                sql: "[Resolution] IS NULL OR [Resolution] IN (1, 2, 3, 4)");

            migrationBuilder.CreateIndex(
                name: "UX_EmailOutbox_RetentionPerRecipient",
                schema: "main",
                table: "EmailOutbox",
                column: "RecipientUserId",
                unique: true,
                filter: "[Kind] = 60 AND [FailedAt] IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_ListingCreations_Author_CreatedAt",
                schema: "main",
                table: "ListingCreations",
                columns: new[] { "AuthorId", "CreatedAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ListingCreations",
                schema: "main");

            migrationBuilder.DropIndex(
                name: "IX_Listings_PurgeQueue",
                schema: "main",
                table: "Listings");

            migrationBuilder.DropIndex(
                name: "IX_Listings_RetentionDue",
                schema: "main",
                table: "Listings");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Listings_RetentionNotice",
                schema: "main",
                table: "Listings");

            migrationBuilder.DropCheckConstraint(
                name: "CK_ListingReports_Resolution",
                schema: "main",
                table: "ListingReports");

            migrationBuilder.DropIndex(
                name: "UX_EmailOutbox_RetentionPerRecipient",
                schema: "main",
                table: "EmailOutbox");

            migrationBuilder.DropColumn(
                name: "RetentionDueAt",
                schema: "main",
                table: "Listings");

            migrationBuilder.DropColumn(
                name: "RetentionNoticeAt",
                schema: "main",
                table: "Listings");

            migrationBuilder.AddCheckConstraint(
                name: "CK_ListingReports_Resolution",
                schema: "main",
                table: "ListingReports",
                sql: "[Resolution] IS NULL OR [Resolution] IN (1, 2, 3)");
        }
    }
}
