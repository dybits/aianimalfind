using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Main.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddContactRequests : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ContactRequests",
                schema: "main",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Origin = table.Column<byte>(type: "tinyint", nullable: false),
                    TargetListingId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AuthorId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RequesterId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Status = table.Column<byte>(type: "tinyint", nullable: false),
                    CancelReason = table.Column<byte>(type: "tinyint", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    RequesterConsentVersion = table.Column<byte>(type: "tinyint", nullable: false),
                    ExpiresAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    ClosedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    AcceptedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    Version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ContactRequests", x => x.Id);
                    table.CheckConstraint("CK_ContactRequests_Accepted", "([Status] = 2 AND [AcceptedAt] IS NOT NULL) OR ([Status] <> 2 AND [AcceptedAt] IS NULL)");
                    table.CheckConstraint("CK_ContactRequests_CancelReason", "([Status] = 5 AND [CancelReason] IN (1, 2, 3)) OR ([Status] <> 5 AND [CancelReason] IS NULL)");
                    table.CheckConstraint("CK_ContactRequests_Expiry", "[ExpiresAt] > [CreatedAt]");
                    table.CheckConstraint("CK_ContactRequests_Open", "([Status] = 1 AND [ClosedAt] IS NULL) OR ([Status] <> 1 AND [ClosedAt] IS NOT NULL)");
                    table.CheckConstraint("CK_ContactRequests_Origin", "[Origin] IN (1, 2)");
                    table.CheckConstraint("CK_ContactRequests_Parties", "[RequesterId] <> [AuthorId]");
                    table.CheckConstraint("CK_ContactRequests_Status", "[Status] IN (1, 2, 3, 4, 5)");
                    table.ForeignKey(
                        name: "FK_ContactRequests_Authors_AuthorId",
                        column: x => x.AuthorId,
                        principalSchema: "main",
                        principalTable: "Authors",
                        principalColumn: "UserId");
                    table.ForeignKey(
                        name: "FK_ContactRequests_Authors_RequesterId",
                        column: x => x.RequesterId,
                        principalSchema: "main",
                        principalTable: "Authors",
                        principalColumn: "UserId");
                    table.ForeignKey(
                        name: "FK_ContactRequests_Listings_TargetListingId",
                        column: x => x.TargetListingId,
                        principalSchema: "main",
                        principalTable: "Listings",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "ContactRequestListings",
                schema: "main",
                columns: table => new
                {
                    ContactRequestId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ListingId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Position = table.Column<byte>(type: "tinyint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ContactRequestListings", x => new { x.ContactRequestId, x.ListingId });
                    table.CheckConstraint("CK_ContactRequestListings_Position", "[Position] BETWEEN 0 AND 2");
                    table.ForeignKey(
                        name: "FK_ContactRequestListings_ContactRequests_ContactRequestId",
                        column: x => x.ContactRequestId,
                        principalSchema: "main",
                        principalTable: "ContactRequests",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ContactRequestListings_Listings_ListingId",
                        column: x => x.ListingId,
                        principalSchema: "main",
                        principalTable: "Listings",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_EmailOutbox_ContactRequestId",
                schema: "main",
                table: "EmailOutbox",
                column: "ContactRequestId");

            migrationBuilder.CreateIndex(
                name: "UX_EmailOutbox_Dedup",
                schema: "main",
                table: "EmailOutbox",
                columns: new[] { "Kind", "ContactRequestId", "RecipientUserId" },
                unique: true,
                filter: "[ContactRequestId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_ContactRequestListings_ListingId",
                schema: "main",
                table: "ContactRequestListings",
                column: "ListingId");

            migrationBuilder.CreateIndex(
                name: "IX_ContactRequests_AuthorId_CreatedAt",
                schema: "main",
                table: "ContactRequests",
                columns: new[] { "AuthorId", "CreatedAt" })
                .Annotation("SqlServer:Include", new[] { "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_ContactRequests_Open_ExpiresAt",
                schema: "main",
                table: "ContactRequests",
                column: "ExpiresAt",
                filter: "[Status] = 1");

            migrationBuilder.CreateIndex(
                name: "IX_ContactRequests_RequesterId_CreatedAt",
                schema: "main",
                table: "ContactRequests",
                columns: new[] { "RequesterId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_ContactRequests_TargetListingId_Status",
                schema: "main",
                table: "ContactRequests",
                columns: new[] { "TargetListingId", "Status" });

            migrationBuilder.CreateIndex(
                name: "UX_ContactRequests_OpenPerRequesterListing",
                schema: "main",
                table: "ContactRequests",
                columns: new[] { "RequesterId", "TargetListingId" },
                unique: true,
                filter: "[Status] = 1");

            migrationBuilder.AddForeignKey(
                name: "FK_EmailOutbox_ContactRequests_ContactRequestId",
                schema: "main",
                table: "EmailOutbox",
                column: "ContactRequestId",
                principalSchema: "main",
                principalTable: "ContactRequests",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_EmailOutbox_ContactRequests_ContactRequestId",
                schema: "main",
                table: "EmailOutbox");

            migrationBuilder.DropTable(
                name: "ContactRequestListings",
                schema: "main");

            migrationBuilder.DropTable(
                name: "ContactRequests",
                schema: "main");

            migrationBuilder.DropIndex(
                name: "IX_EmailOutbox_ContactRequestId",
                schema: "main",
                table: "EmailOutbox");

            migrationBuilder.DropIndex(
                name: "UX_EmailOutbox_Dedup",
                schema: "main",
                table: "EmailOutbox");
        }
    }
}
