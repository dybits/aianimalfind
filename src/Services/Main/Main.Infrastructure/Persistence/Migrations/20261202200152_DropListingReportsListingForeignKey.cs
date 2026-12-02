using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Main.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class DropListingReportsListingForeignKey : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_ListingReports_Listings_ListingId",
                schema: "main",
                table: "ListingReports");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddForeignKey(
                name: "FK_ListingReports_Listings_ListingId",
                schema: "main",
                table: "ListingReports",
                column: "ListingId",
                principalSchema: "main",
                principalTable: "Listings",
                principalColumn: "Id");
        }
    }
}
