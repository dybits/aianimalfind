using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Main.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AccountErasure : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_ModerationActions_Listings_ListingId",
                schema: "main",
                table: "ModerationActions");

            migrationBuilder.AlterColumn<string>(
                name: "ActorEmail",
                schema: "main",
                table: "ModerationActions",
                type: "nvarchar(254)",
                maxLength: 254,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(254)",
                oldMaxLength: 254);

            migrationBuilder.AlterColumn<string>(
                name: "Email",
                schema: "main",
                table: "Authors",
                type: "nvarchar(254)",
                maxLength: 254,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(254)",
                oldMaxLength: 254);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ErasedAt",
                schema: "main",
                table: "Authors",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "PhotoFolderErasures",
                schema: "main",
                columns: table => new
                {
                    ListingId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RequestedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Attempts = table.Column<int>(type: "int", nullable: false),
                    NextAttemptAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PhotoFolderErasures", x => x.ListingId);
                });

            migrationBuilder.AddCheckConstraint(
                name: "CK_Authors_Erased",
                schema: "main",
                table: "Authors",
                sql: "([ErasedAt] IS NULL AND [Email] IS NOT NULL) OR ([ErasedAt] IS NOT NULL AND [Email] IS NULL)");

            migrationBuilder.CreateIndex(
                name: "IX_PhotoFolderErasures_NextAttemptAt",
                schema: "main",
                table: "PhotoFolderErasures",
                column: "NextAttemptAt");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Works only BEFORE the first account erasure (FEAT-010): afterwards the tombstone authors have no email and the
            // moderation audit rows may point at hard-deleted listings, so the NOT NULL columns and the foreign key cannot come
            // back (the same limit as RemoveListingContact). Erased data is never restored.
            migrationBuilder.DropTable(
                name: "PhotoFolderErasures",
                schema: "main");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Authors_Erased",
                schema: "main",
                table: "Authors");

            migrationBuilder.DropColumn(
                name: "ErasedAt",
                schema: "main",
                table: "Authors");

            migrationBuilder.AlterColumn<string>(
                name: "ActorEmail",
                schema: "main",
                table: "ModerationActions",
                type: "nvarchar(254)",
                maxLength: 254,
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "nvarchar(254)",
                oldMaxLength: 254,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "Email",
                schema: "main",
                table: "Authors",
                type: "nvarchar(254)",
                maxLength: 254,
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "nvarchar(254)",
                oldMaxLength: 254,
                oldNullable: true);

            migrationBuilder.AddForeignKey(
                name: "FK_ModerationActions_Listings_ListingId",
                schema: "main",
                table: "ModerationActions",
                column: "ListingId",
                principalSchema: "main",
                principalTable: "Listings",
                principalColumn: "Id");
        }
    }
}
