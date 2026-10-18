using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Main.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddRestoreStatusAndAuditOutcome : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "ActiveLimitApplied",
                schema: "main",
                table: "ModerationActions",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<byte>(
                name: "ResultingStatus",
                schema: "main",
                table: "ModerationActions",
                type: "tinyint",
                nullable: true);

            migrationBuilder.AddColumn<byte>(
                name: "StatusBeforeRemoval",
                schema: "main",
                table: "Listings",
                type: "tinyint",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_ModerationActions_ResultingStatus",
                schema: "main",
                table: "ModerationActions",
                sql: "[ResultingStatus] IS NULL OR [ResultingStatus] IN (1, 2, 3)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Listings_StatusBeforeRemoval",
                schema: "main",
                table: "Listings",
                sql: "[StatusBeforeRemoval] IS NULL OR [StatusBeforeRemoval] IN (1, 2)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_ModerationActions_ResultingStatus",
                schema: "main",
                table: "ModerationActions");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Listings_StatusBeforeRemoval",
                schema: "main",
                table: "Listings");

            migrationBuilder.DropColumn(
                name: "ActiveLimitApplied",
                schema: "main",
                table: "ModerationActions");

            migrationBuilder.DropColumn(
                name: "ResultingStatus",
                schema: "main",
                table: "ModerationActions");

            migrationBuilder.DropColumn(
                name: "StatusBeforeRemoval",
                schema: "main",
                table: "Listings");
        }
    }
}
