using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Main.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ChipMatching : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // FEAT-017 data steps (hand-written, expand only). The old validator allowed no spaces or dashes, so this only upper-cases in practice.
            migrationBuilder.Sql(
                "UPDATE [main].[Listings] SET [ChipNumber] = UPPER(REPLACE(REPLACE([ChipNumber], N' ', N''), N'-', N'')) WHERE [ChipNumber] IS NOT NULL;");

            // A deleted listing keeps no chip number (privacy, US-11).
            migrationBuilder.Sql(
                "UPDATE [main].[Listings] SET [ChipNumber] = NULL WHERE [IsDeleted] = 1;");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ChipMatchSince",
                schema: "main",
                table: "Listings",
                type: "datetimeoffset",
                nullable: true);

            // Existing chips take part in matching from the migration on. EXEC makes it a batch of its own, so the script also compiles
            // when the whole file is run in one go (the new column does not exist when that batch is compiled).
            migrationBuilder.Sql(
                "EXEC(N'UPDATE [main].[Listings] SET [ChipMatchSince] = SYSUTCDATETIME() WHERE [IsDeleted] = 0 AND [ChipNumber] IS NOT NULL;');");

            migrationBuilder.CreateTable(
                name: "ListingAiSignals",
                schema: "main",
                columns: table => new
                {
                    ListingId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false),
                    SignalledAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ListingAiSignals", x => x.ListingId);
                    table.ForeignKey(
                        name: "FK_ListingAiSignals_Listings_ListingId",
                        column: x => x.ListingId,
                        principalSchema: "main",
                        principalTable: "Listings",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "MatchDismissals",
                schema: "main",
                columns: table => new
                {
                    ListingId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CounterpartListingId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DismissedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MatchDismissals", x => new { x.ListingId, x.CounterpartListingId });
                    table.ForeignKey(
                        name: "FK_MatchDismissals_Listings_ListingId",
                        column: x => x.ListingId,
                        principalSchema: "main",
                        principalTable: "Listings",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "MatchSeen",
                schema: "main",
                columns: table => new
                {
                    ListingId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SeenAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MatchSeen", x => x.ListingId);
                    table.ForeignKey(
                        name: "FK_MatchSeen_Listings_ListingId",
                        column: x => x.ListingId,
                        principalSchema: "main",
                        principalTable: "Listings",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_Listings_ChipMatch",
                schema: "main",
                table: "Listings",
                columns: new[] { "ChipNumber", "Type" },
                filter: "[ChipNumber] IS NOT NULL")
                .Annotation("SqlServer:Include", new[] { "Status", "IsDeleted", "AuthorId", "ChipMatchSince", "CreatedAt" });

            migrationBuilder.AddCheckConstraint(
                name: "CK_Listings_ChipMatchSince",
                schema: "main",
                table: "Listings",
                sql: "[ChipMatchSince] IS NULL OR [ChipNumber] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_MatchDismissals_CounterpartListingId",
                schema: "main",
                table: "MatchDismissals",
                column: "CounterpartListingId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The upper-casing of stored chips is not reverted (harmless), and chips erased from deleted listings are gone for good.
            migrationBuilder.DropTable(
                name: "ListingAiSignals",
                schema: "main");

            migrationBuilder.DropTable(
                name: "MatchDismissals",
                schema: "main");

            migrationBuilder.DropTable(
                name: "MatchSeen",
                schema: "main");

            migrationBuilder.DropIndex(
                name: "IX_Listings_ChipMatch",
                schema: "main",
                table: "Listings");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Listings_ChipMatchSince",
                schema: "main",
                table: "Listings");

            migrationBuilder.DropColumn(
                name: "ChipMatchSince",
                schema: "main",
                table: "Listings");
        }
    }
}
