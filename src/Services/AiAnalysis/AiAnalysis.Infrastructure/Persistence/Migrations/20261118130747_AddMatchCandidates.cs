using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AiAnalysis.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddMatchCandidates : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "MatchCandidates",
                schema: "ai",
                columns: table => new
                {
                    LostListingId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    FoundListingId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Score = table.Column<decimal>(type: "decimal(4,3)", nullable: false),
                    Similarity = table.Column<decimal>(type: "decimal(4,3)", nullable: false),
                    DistanceMetres = table.Column<int>(type: "int", nullable: false),
                    DaysApart = table.Column<short>(type: "smallint", nullable: false),
                    ReasonMask = table.Column<int>(type: "int", nullable: false),
                    ModelId = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false),
                    ComputedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MatchCandidates", x => new { x.LostListingId, x.FoundListingId });
                    table.CheckConstraint("CK_MatchCandidates_Score", "[Score] BETWEEN 0 AND 1");
                    table.ForeignKey(
                        name: "FK_MatchCandidates_Listings_FoundListingId",
                        column: x => x.FoundListingId,
                        principalSchema: "ai",
                        principalTable: "Listings",
                        principalColumn: "ListingId");
                    table.ForeignKey(
                        name: "FK_MatchCandidates_Listings_LostListingId",
                        column: x => x.LostListingId,
                        principalSchema: "ai",
                        principalTable: "Listings",
                        principalColumn: "ListingId");
                });

            migrationBuilder.CreateIndex(
                name: "IX_MatchCandidates_FoundListingId",
                schema: "ai",
                table: "MatchCandidates",
                column: "FoundListingId")
                .Annotation("SqlServer:Include", new[] { "Score" });

            migrationBuilder.CreateIndex(
                name: "IX_MatchCandidates_Lost_Score",
                schema: "ai",
                table: "MatchCandidates",
                columns: new[] { "LostListingId", "Score" },
                descending: new[] { false, true });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "MatchCandidates",
                schema: "ai");
        }
    }
}
