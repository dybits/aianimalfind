using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Main.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class RemoveListingContact : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Irreversible erase (US-5, ADR-0020): the shared phone numbers and email flags are overwritten before the columns go, so no
            // value survives in pages, and the table is rebuilt at the end so the dropped bytes do not linger. No notice to the authors.
            migrationBuilder.Sql(
                "UPDATE [main].[Listings] SET [ContactPhone] = NULL, [ShowEmail] = 0 WHERE [ContactPhone] IS NOT NULL OR [ShowEmail] = 1;");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Listings_ContactPhone",
                schema: "main",
                table: "Listings");

            migrationBuilder.DropColumn(
                name: "ContactPhone",
                schema: "main",
                table: "Listings");

            migrationBuilder.DropColumn(
                name: "ShowEmail",
                schema: "main",
                table: "Listings");

            migrationBuilder.Sql("ALTER TABLE [main].[Listings] REBUILD;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Structure only: the erased values are gone for good, so the columns come back empty.
            migrationBuilder.AddColumn<string>(
                name: "ContactPhone",
                schema: "main",
                table: "Listings",
                type: "varchar(16)",
                unicode: false,
                maxLength: 16,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "ShowEmail",
                schema: "main",
                table: "Listings",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddCheckConstraint(
                name: "CK_Listings_ContactPhone",
                schema: "main",
                table: "Listings",
                sql: "[ContactPhone] IS NULL OR LEN([ContactPhone]) BETWEEN 7 AND 16");
        }
    }
}
