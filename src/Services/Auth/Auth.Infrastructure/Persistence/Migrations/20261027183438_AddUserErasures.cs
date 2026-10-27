using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Auth.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddUserErasures : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "UserErasures",
                schema: "auth",
                columns: table => new
                {
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RequestedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    MainErasedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    Attempts = table.Column<int>(type: "int", nullable: false),
                    NextAttemptAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    LastFailure = table.Column<byte>(type: "tinyint", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_UserErasures", x => x.UserId);
                    table.CheckConstraint("CK_UserErasures_Done", "([MainErasedAt] IS NULL AND [NextAttemptAt] IS NOT NULL) OR ([MainErasedAt] IS NOT NULL AND [NextAttemptAt] IS NULL)");
                });

            migrationBuilder.CreateIndex(
                name: "IX_UserErasures_Pending",
                schema: "auth",
                table: "UserErasures",
                column: "NextAttemptAt",
                filter: "[MainErasedAt] IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "UserErasures",
                schema: "auth");
        }
    }
}
