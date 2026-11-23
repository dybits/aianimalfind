using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AiAnalysis.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddAnalysisHold : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_Listings_AnalysisState",
                schema: "ai",
                table: "Listings");

            migrationBuilder.AddColumn<bool>(
                name: "AnalysisHeld",
                schema: "ai",
                table: "Listings",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddCheckConstraint(
                name: "CK_Listings_AnalysisState",
                schema: "ai",
                table: "Listings",
                sql: "[AnalysisState] BETWEEN 0 AND 6");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_Listings_AnalysisState",
                schema: "ai",
                table: "Listings");

            migrationBuilder.DropColumn(
                name: "AnalysisHeld",
                schema: "ai",
                table: "Listings");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Listings_AnalysisState",
                schema: "ai",
                table: "Listings",
                sql: "[AnalysisState] BETWEEN 0 AND 5");
        }
    }
}
