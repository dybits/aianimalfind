using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Auth.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class GoogleSignInAndSessionStamp : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_UserLogins_UserId",
                schema: "auth",
                table: "UserLogins");

            // Existing sessions get 32 zero bytes: that never equals the SHA-256 of a real security stamp, so they can no
            // longer be rotated (one new login). The model itself has no default, so an unset hash fails closed.
            migrationBuilder.AddColumn<byte[]>(
                name: "StampHash",
                schema: "auth",
                table: "RefreshSessions",
                type: "binary(32)",
                nullable: false,
                defaultValue: new byte[32]);

            migrationBuilder.CreateTable(
                name: "GoogleSignInRedemptions",
                schema: "auth",
                columns: table => new
                {
                    Nonce = table.Column<byte[]>(type: "binary(32)", nullable: false),
                    RedeemedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    ExpiresAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GoogleSignInRedemptions", x => x.Nonce);
                });

            migrationBuilder.CreateIndex(
                name: "UX_UserLogins_UserId_LoginProvider",
                schema: "auth",
                table: "UserLogins",
                columns: new[] { "UserId", "LoginProvider" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_GoogleSignInRedemptions_ExpiresAt",
                schema: "auth",
                table: "GoogleSignInRedemptions",
                column: "ExpiresAt");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "GoogleSignInRedemptions",
                schema: "auth");

            migrationBuilder.DropIndex(
                name: "UX_UserLogins_UserId_LoginProvider",
                schema: "auth",
                table: "UserLogins");

            migrationBuilder.DropColumn(
                name: "StampHash",
                schema: "auth",
                table: "RefreshSessions");

            migrationBuilder.CreateIndex(
                name: "IX_UserLogins_UserId",
                schema: "auth",
                table: "UserLogins",
                column: "UserId");
        }
    }
}
