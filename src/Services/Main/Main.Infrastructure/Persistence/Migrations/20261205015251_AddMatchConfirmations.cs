using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Main.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddMatchConfirmations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "MatchConfirmations",
                schema: "main",
                columns: table => new
                {
                    ListingId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CounterpartListingId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ConfirmedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    MatchKind = table.Column<byte>(type: "tinyint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MatchConfirmations", x => new { x.ListingId, x.CounterpartListingId });
                    table.CheckConstraint("CK_MatchConfirmations_Kind", "[MatchKind] IN (1, 2)");
                    table.CheckConstraint("CK_MatchConfirmations_Pair", "[ListingId] <> [CounterpartListingId]");
                    table.ForeignKey(
                        name: "FK_MatchConfirmations_Listings_ListingId",
                        column: x => x.ListingId,
                        principalSchema: "main",
                        principalTable: "Listings",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_MatchConfirmations_CounterpartListingId",
                schema: "main",
                table: "MatchConfirmations",
                column: "CounterpartListingId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "MatchConfirmations",
                schema: "main");
        }
    }
}
