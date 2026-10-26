using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Main.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddFoundWhereNow : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<byte>(
                name: "WhereNow",
                schema: "main",
                table: "Listings",
                type: "tinyint",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "WhereNowName",
                schema: "main",
                table: "Listings",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            // Backfill (US-4): every Found listing that is not a sighting was kept by its finder, so it becomes "With the finder".
            // All rows, also Closed, Removed and soft-deleted ones: the consistency constraint below covers every row. Lost listings and
            // sightings stay NULL.
            migrationBuilder.Sql(
                "UPDATE [main].[Listings] SET [WhereNow] = 1 WHERE [Type] = 2 AND [SightingOnly] = 0 AND [WhereNow] IS NULL;");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Listings_WhereNow",
                schema: "main",
                table: "Listings",
                sql: "[WhereNow] IS NULL OR [WhereNow] IN (1, 2, 3)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Listings_WhereNowConsistency",
                schema: "main",
                table: "Listings",
                sql: "([WhereNow] IS NULL AND [WhereNowName] IS NULL AND ([Type] = 1 OR [SightingOnly] = 1)) OR ([Type] = 2 AND [SightingOnly] = 0 AND (([WhereNow] = 1 AND [WhereNowName] IS NULL) OR ([WhereNow] IN (2, 3) AND [WhereNowName] IS NOT NULL AND LEN([WhereNowName]) BETWEEN 2 AND 100)))");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_Listings_WhereNow",
                schema: "main",
                table: "Listings");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Listings_WhereNowConsistency",
                schema: "main",
                table: "Listings");

            migrationBuilder.DropColumn(
                name: "WhereNow",
                schema: "main",
                table: "Listings");

            migrationBuilder.DropColumn(
                name: "WhereNowName",
                schema: "main",
                table: "Listings");
        }
    }
}
